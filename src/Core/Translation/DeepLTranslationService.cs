using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace AlctClient.Core;

public sealed class DeepLTranslationService : ITranslationService
{
    private static readonly HttpClient _defaultHttp = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    });
    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly string _baseUrl;

    public DeepLTranslationService(string apiKey) : this(apiKey, _defaultHttp) { }

    internal DeepLTranslationService(string apiKey, HttpClient http)
    {
        _apiKey = apiKey;
        _http = http;
        _baseUrl = apiKey.EndsWith(":fx")
            ? "https://api-free.deepl.com/v2/translate"
            : "https://api.deepl.com/v2/translate";
    }

    // 도착 언어 코드 — 출발 언어와 달리 지역 변형을 지정할 수 있다
    private string MapTargetCode(string bcp47) => bcp47 switch
    {
        "en-US" => "EN-US",
        "zh-CN" => "ZH-HANS",
        _       => MapLanguageCode(bcp47),
    };

    // 출발 언어 코드
    public string MapLanguageCode(string bcp47) => bcp47 switch
    {
        "ja-JP" => "JA",
        "zh-CN" => "ZH",
        "en-US" => "EN",
        _ => bcp47.Split('-')[0].ToUpperInvariant(),
    };

    public async Task<string> TranslateToUserAsync(string text, string sourceLang, string userLang, string? context = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrEmpty(_apiKey)) return text;

        // 줄별로 배열에 담아 전송 — DeepL이 줄을 병합하지 않고 1:1 번역 보장
        var lines = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        var payload = new Dictionary<string, object>
        {
            ["text"] = lines,
            ["source_lang"] = MapLanguageCode(sourceLang),
            ["target_lang"] = MapTargetCode(userLang),
            ["tag_handling"] = "xml",
            ["ignore_tags"] = new[] { "x" },
        };
        // DeepL 공식 context 파라미터 — 번역되지 않고 참고만 되며 과금에 포함되지 않음
        if (!string.IsNullOrWhiteSpace(context))
            payload["context"] = context;

        var results = await CallDeepLArrayAsync(payload, ct);
        return string.Join("\n", results.Select(StripXTags));
    }

    // DeepL 권장 한도: 요청당 최대 50개 text, 본문 128 KiB. 보수적으로 잡아 묶음당 1회 요청.
    private const int MAX_BATCH_ITEMS = 50;
    private const int MAX_BATCH_CHARS = 100_000;

    public async Task<IReadOnlyList<string>> TranslateBatchToUserAsync(IReadOnlyList<TranslationItem> items, string userLang, CancellationToken ct = default)
    {
        var results = items.Select(i => StripXTags(i.Text)).ToArray();
        if (string.IsNullOrEmpty(_apiKey)) return results;

        // 요청 하나에 출발 언어는 하나뿐이라 언어별로 나눠 보내고, 결과는 원래 자리에 넣는다
        foreach (var group in items.Select((item, index) => (item, index)).GroupBy(x => x.item.SourceLang))
        {
            var indexes = group.Select(x => x.index).ToList();
            int done = 0;
            // 줄 배열을 그대로 보내 1:1 번역 보장 — 묶음이 한도를 넘으면 여러 요청으로 분할
            foreach (var chunk in BatchChunker.Chunk(group.Select(x => x.item.Text).ToList(), MAX_BATCH_ITEMS, MAX_BATCH_CHARS))
            {
                var payload = new Dictionary<string, object>
                {
                    ["text"] = chunk,
                    ["source_lang"] = MapLanguageCode(group.Key),
                    ["target_lang"] = MapTargetCode(userLang),
                    ["tag_handling"] = "xml",
                    ["ignore_tags"] = new[] { "x" },
                };
                var translated = await RequestTimeout.RunAsync(limit => CallDeepLArrayAsync(payload, limit), ct);
                for (int i = 0; i < Math.Min(translated.Length, chunk.Count); i++)
                    results[indexes[done + i]] = StripXTags(translated[i]);
                done += chunk.Count;
            }
        }
        return results;
    }

    public async Task<string> TranslateFromUserAsync(string text, string userLang, string targetLang, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrEmpty(_apiKey)) return text;

        var payload = new
        {
            text = new[] { text },
            source_lang = MapLanguageCode(userLang),
            target_lang = MapTargetCode(targetLang),
        };
        return await RequestTimeout.RunAsync(limit => CallDeepLAsync(payload, limit), ct);
    }

    private static string StripXTags(string text) =>
        WebUtility.HtmlDecode(text.Replace("<x>", "").Replace("</x>", "").Trim());

    // DeepL 무료 한도(계정당 평생 100만 자)는 소진 시 갱신되지 않음 — HTTP 456.
    // 재개 시각이 없으므로 영구 차단(MaxValue)으로 신호 → 음성 핸들러가 1회 안내 후 요청 중단
    private static TranslationRateLimitException QuotaException() =>
        new("[DeepL] 무료 번역 한도(100만 자)를 모두 소진했어요.", DateTime.MaxValue);

    private async Task<string> CallDeepLAsync(object payload, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl)
        {
            Content = JsonContent.Create(payload),
        };
        request.Headers.Add("Authorization", $"DeepL-Auth-Key {_apiKey}");

        var response = await _http.SendAsync(request, ct);
        if ((int)response.StatusCode == 456) throw QuotaException();
        response.EnsureSuccessStatusCode();

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return doc.RootElement
            .GetProperty("translations")[0]
            .GetProperty("text")
            .GetString() ?? string.Empty;
    }

    private async Task<string[]> CallDeepLArrayAsync(object payload, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl)
        {
            Content = JsonContent.Create(payload),
        };
        request.Headers.Add("Authorization", $"DeepL-Auth-Key {_apiKey}");

        var response = await _http.SendAsync(request, ct);
        if ((int)response.StatusCode == 456) throw QuotaException();
        response.EnsureSuccessStatusCode();

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var arr = doc.RootElement.GetProperty("translations");
        return Enumerable.Range(0, arr.GetArrayLength())
            .Select(i => arr[i].GetProperty("text").GetString() ?? string.Empty)
            .ToArray();
    }
}
