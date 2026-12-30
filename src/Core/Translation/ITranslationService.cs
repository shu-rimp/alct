using System.Net;

namespace AlctClient.Core;

// 묶음 번역의 한 줄. 화면에는 여러 언어가 섞이므로 출발 언어를 줄마다 정한다(LanguageDetector).
public readonly record struct TranslationItem(string Text, string SourceLang);

// 언어는 모두 BCP-47("ko-KR", "ja-JP", "zh-CN", "en-US").
// 내 언어(userLang) = 자막·채팅 번역의 도착 언어이자 입력 번역의 출발 언어.
public interface ITranslationService
{
    // context: 직전 발화들(원어) — 짧은 문장의 번역 정확도를 높이는 참고용, 번역 대상 아님
    Task<string> TranslateToUserAsync(string text, string sourceLang, string userLang, string? context = null, CancellationToken ct = default);
    Task<string> TranslateFromUserAsync(string text, string userLang, string targetLang, CancellationToken ct = default);

    // 여러 텍스트(채팅 오버레이의 줄별 영역)를 내 언어로 번역. 결과는 입력과 같은 개수·순서로 1:1 대응한다.
    // 대량 입력은 엔진별 안전 한도(분당/출력토큰/쿼리길이)에 맞춰 내부에서 나눠 보낸다.
    Task<IReadOnlyList<string>> TranslateBatchToUserAsync(IReadOnlyList<TranslationItem> items, string userLang, CancellationToken ct = default);

    string MapLanguageCode(string bcp47);

    // 채팅 텍스트는 DeepL의 XML 태그 처리에 맞춰 이스케이프돼 온다(ChatSlangNormalizer). 태그를 모르는 엔진에는 원래 글자로 되돌려 보낸다.
    static string StripXmlTags(string text) =>
        WebUtility.HtmlDecode(text.Replace("<x>", "").Replace("</x>", "")).Trim();

    // LLM 프롬프트에 넣을 언어명 — 한국어 명("일본어")을 쓰면 입력에 섞인 한국어와 충돌해 모델이 한국어로 번역해버려 영어로 명시
    static string EnglishName(string bcp47) => bcp47 switch
    {
        "ko-KR" => "Korean",
        "ja-JP" => "Japanese",
        "zh-CN" => "Simplified Chinese",
        "en-US" => "English",
        _       => bcp47,
    };
}

public enum TranslationEngine { MyMemory, DeepL, Gemini, Langbly, GeminiLive }

// 번역 엔진의 사용량/속도 제한 초과. RetryAtUtc는 재개 가능 시각(엔진이 응답에서 산출, 폴백 포함)
public sealed class TranslationRateLimitException : Exception
{
    public string Engine { get; }
    public QuotaKind Kind { get; }
    public DateTime RetryAtUtc { get; }

    public TranslationRateLimitException(string engine, QuotaKind kind, DateTime retryAtUtc)
        : base($"[{engine}] {kind} quota reached") => (Engine, Kind, RetryAtUtc) = (engine, kind, retryAtUtc);
}

// 한도의 종류 — 안내 문구는 표시할 때 UI 언어로 만든다("Quota." + 이름)
public enum QuotaKind { Daily, Minute, Exhausted }

// 번역 엔진이 제한 시간 안에 응답하지 않음
public sealed class TranslationTimeoutException(int timeoutMs) : Exception($"No response in {timeoutMs}ms");
