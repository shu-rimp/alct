using AlctClient.Utils;

namespace AlctClient.Core;

// 번역 요청 직전에 용어집 치환을 적용하는 데코레이터 — 엔진 종류와 무관하게 동작
// 용어집은 '한국어: [원어 표기]' 데이터라 내 언어가 한국어일 때만 적용한다.
public sealed class GlossaryTranslationDecorator : ITranslationService
{
    private readonly ITranslationService _inner;
    private readonly GlossaryService _glossary;

    public GlossaryTranslationDecorator(ITranslationService inner, GlossaryService glossary)
    {
        _inner = inner;
        _glossary = glossary;
    }

    public Task<string> TranslateToUserAsync(string text, string sourceLang, string userLang, string? context = null, CancellationToken ct = default)
    {
        var applied = Apply(text, sourceLang, userLang);
        // 디버깅 용 로그 — STT/OCR이 실제로 출력한 표기를 코드포인트까지 기록 (들리는 발음과 다른 경우가 많음). 필요시 해제
        // var codepoints = string.Join(" ", text.Take(40).Select(c => ((int)c).ToString("X4")));
        // Logger.Info("Glossary", $"lang={sourceLang} | in=[{text}] | out=[{applied}] | cp={codepoints}");
        return _inner.TranslateToUserAsync(applied, sourceLang, userLang, context, ct);
    }

    public Task<IReadOnlyList<string>> TranslateBatchToUserAsync(IReadOnlyList<TranslationItem> items, string userLang, CancellationToken ct = default)
    {
        var applied = items.Select(i => i with { Text = Apply(i.Text, i.SourceLang, userLang) }).ToList();
        return _inner.TranslateBatchToUserAsync(applied, userLang, ct);
    }

    // 내가 쓴 글을 외국어로 바꾸는 입력 번역은 용어집 대상 아님
    public Task<string> TranslateFromUserAsync(string text, string userLang, string targetLang, CancellationToken ct = default)
        => _inner.TranslateFromUserAsync(text, userLang, targetLang, ct);

    private string Apply(string text, string sourceLang, string userLang) =>
        userLang == "ko-KR" ? _glossary.Apply(text, sourceLang) : text;

    public string MapLanguageCode(string bcp47) => _inner.MapLanguageCode(bcp47);
}
