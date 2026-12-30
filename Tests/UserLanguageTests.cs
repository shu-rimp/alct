using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using AlctClient.Core;

namespace AlctClient.Tests;

// 내 언어(도착 언어)를 고를 수 있게 된 뒤의 요청 내용 — 엔진마다 언어 코드가 다르다
public class UserLanguageTests
{
    private sealed class Recorder(string response, TimeSpan delay = default) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        public List<string> Urls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            lock (Bodies)
            {
                Bodies.Add(body);
                Urls.Add(Uri.UnescapeDataString(request.RequestUri!.ToString()));
            }
            await Task.Delay(delay, ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }

    private const string MYMEMORY_OK = """{"responseStatus":200,"responseData":{"translatedText":"ok"}}""";
    private const string GEMINI_OK = """{"candidates":[{"content":{"parts":[{"text":"1. ok"}]}}]}""";
    private const string DEEPL_OK = """{"translations":[{"text":"ok"}]}""";

    private static string GeminiPrompt(string body)
    {
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()!;
    }

    private static string OtherLang(string userLang) => userLang == "ja-JP" ? "zh-CN" : "ja-JP";

    [Theory]
    [InlineData("ko-KR", "KO", "KO")]
    [InlineData("ja-JP", "JA", "JA")]
    [InlineData("zh-CN", "ZH-HANS", "ZH")]
    [InlineData("en-US", "EN-US", "EN")]
    public async Task DeepL_UsesTargetVariant_ButPlainSourceCode(string userLang, string target, string source)
    {
        var rec = new Recorder(DEEPL_OK);
        var svc = new DeepLTranslationService("key:fx", new HttpClient(rec));

        await svc.TranslateToUserAsync("x", OtherLang(userLang), userLang);
        await svc.TranslateBatchToUserAsync([new("x", OtherLang(userLang))], userLang);
        await svc.TranslateFromUserAsync("x", userLang, OtherLang(userLang));

        string Field(int i, string name) => JsonDocument.Parse(rec.Bodies[i]).RootElement.GetProperty(name).GetString()!;
        Assert.Equal(target, Field(0, "target_lang"));
        Assert.Equal(target, Field(1, "target_lang"));
        Assert.Equal(source, Field(2, "source_lang"));
    }

    [Theory]
    [InlineData("ko-KR", "ko")]
    [InlineData("ja-JP", "ja")]
    [InlineData("zh-CN", "zh-CN")]
    [InlineData("en-US", "en")]
    public async Task MyMemory_SendsLanguagePair(string userLang, string code)
    {
        var rec = new Recorder(MYMEMORY_OK);
        var svc = new MyMemoryTranslationService(new HttpClient(rec));
        var other = OtherLang(userLang);
        var otherCode = svc.MapLanguageCode(other);

        await svc.TranslateToUserAsync("x", other, userLang);
        await svc.TranslateBatchToUserAsync([new("x", other)], userLang);
        await svc.TranslateFromUserAsync("x", userLang, other);

        Assert.EndsWith($"langpair={otherCode}|{code}", rec.Urls[0]);
        Assert.EndsWith($"langpair={otherCode}|{code}", rec.Urls[1]);
        Assert.EndsWith($"langpair={code}|{otherCode}", rec.Urls[2]);
    }

    [Theory]
    [InlineData("ko-KR", "Korean")]
    [InlineData("ja-JP", "Japanese")]
    [InlineData("zh-CN", "Simplified Chinese")]
    [InlineData("en-US", "English")]
    public async Task Gemini_NamesTheTargetLanguage(string userLang, string name)
    {
        var rec = new Recorder(GEMINI_OK);
        var svc = new GeminiTranslationService("key", new HttpClient(rec));

        await svc.TranslateToUserAsync("x", OtherLang(userLang), userLang);
        await svc.TranslateBatchToUserAsync([new("x", OtherLang(userLang))], userLang);
        await svc.TranslateFromUserAsync("x", OtherLang(userLang), userLang);

        Assert.Contains($"Translate each line below to {name},", GeminiPrompt(rec.Bodies[0]));
        Assert.Contains($"Translate each numbered line below to {name}.", GeminiPrompt(rec.Bodies[1]));
        Assert.Contains($"Translate the following text into {name},", GeminiPrompt(rec.Bodies[2]));
    }

    [Fact]
    public async Task GeminiLive_ChangesTargetLanguage_WithoutReconnecting()
    {
        using var server = new TranslationMockServer();
        server.Start();
        using var svc = new GeminiLiveTranslationService("key", server.WsEndpoint);

        string[] langs = ["ko-KR", "ja-JP", "zh-CN", "en-US"];
        foreach (var lang in langs) await svc.TranslateToUserAsync("x", OtherLang(lang), lang);

        string[] names = ["Korean", "Japanese", "Simplified Chinese", "English"];
        Assert.Equal(4, server.Turns.Count);
        Assert.All(server.Turns.Zip(names), p => Assert.Contains($"Translate this line to {p.Second}:", p.First));
        Assert.Equal(1, server.ConnectionCount);
        Assert.DoesNotContain("Korean", server.Setup);
    }

    [Fact]
    public async Task DeepL_Batch_SplitsBySourceLanguage_AndKeepsOrder()
    {
        var svc = new DeepLTranslationService("key:fx", new HttpClient(new EchoDeepL()));

        var result = await svc.TranslateBatchToUserAsync(
            [new("a", "ja-JP"), new("b", "zh-CN"), new("c", "ja-JP")], "en-US");

        Assert.Equal(["JA:a", "ZH:b", "JA:c"], result);
    }

    private sealed class EchoDeepL : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var source = doc.RootElement.GetProperty("source_lang").GetString();
            var translations = doc.RootElement.GetProperty("text").EnumerateArray().Select(t => new { text = $"{source}:{t.GetString()}" });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { translations })) };
        }
    }

    // 채팅 텍스트의 XML 이스케이프는 DeepL용이다 — 다른 엔진에 &amp; 같은 글자가 그대로 가면 안 된다
    [Fact]
    public async Task EscapedText_IsRestored_ForEnginesWithoutTagHandling()
    {
        var gemini = new Recorder(GEMINI_OK);
        var myMemory = new Recorder(MYMEMORY_OK);
        TranslationItem[] items = [new("you &amp; me &lt;3", "en-US")];

        await new GeminiTranslationService("key", new HttpClient(gemini)).TranslateBatchToUserAsync(items, "ko-KR");
        await new MyMemoryTranslationService(new HttpClient(myMemory)).TranslateBatchToUserAsync(items, "ko-KR");

        Assert.Contains("1. you & me <3", GeminiPrompt(gemini.Bodies[0]));
        Assert.Contains("q=you & me <3&langpair", myMemory.Urls[0]);
    }

    [Fact]
    public async Task Glossary_AppliesOnlyWhenUserLanguageIsKorean()
    {
        var glossary = new GlossaryService("""{ "languages": { "ja-JP": { "윙맨": ["ウィングマン"] } } }""");
        var rec = new Recorder(MYMEMORY_OK);
        var svc = new GlossaryTranslationDecorator(new MyMemoryTranslationService(new HttpClient(rec)), glossary);

        await svc.TranslateToUserAsync("ウィングマン強い", "ja-JP", "en-US");
        await svc.TranslateBatchToUserAsync([new("ウィングマン強い", "ja-JP")], "en-US");
        await svc.TranslateToUserAsync("ウィングマン強い", "ja-JP", "ko-KR");

        Assert.Contains("ウィングマン", rec.Urls[0]);
        Assert.Contains("ウィングマン", rec.Urls[1]);
        Assert.DoesNotContain("ウィングマン", rec.Urls[2]);
    }

    [Fact]
    public async Task RequestTimeout_ThrowsTimeout_ButKeepsCallerCancellation()
    {
        await Assert.ThrowsAsync<TranslationTimeoutException>(() =>
            RequestTimeout.RunAsync(async ct => { await Task.Delay(-1, ct); return 0; }, default, timeoutMs: 50));

        using var cancelled = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RequestTimeout.RunAsync(async ct => { await Task.Delay(-1, ct); return 0; }, cancelled.Token));
    }

    [Fact]
    public void ExistingUsers_KeepKorean_NewUsersHaveNoChoiceYet()
    {
        var existing = JsonSerializer.Deserialize<UserSettings>("""{ "SourceLang": "zh-CN", "OnboardingComplete": true }""")!;
        existing.Migrate();
        Assert.Equal("ko-KR", existing.UserLang);
        Assert.Equal("zh-CN", existing.SourceLang);

        var chosen = new UserSettings { OnboardingComplete = true, UserLang = "en-US" };
        chosen.Migrate();
        Assert.Equal("en-US", chosen.UserLang);

        var fresh = new UserSettings();
        fresh.Migrate();
        Assert.Null(fresh.UserLang);
    }

    [Theory]
    [InlineData("en-US", "zh-CN")]  // 영어 인식은 중국어 팩에 들어 있다
    [InlineData("ja-JP", "ja-JP")]
    [InlineData("ko-KR", "ko-KR")]
    public void RequiredPack_MapsEnglishToChinese(string lang, string pack)
        => Assert.Equal(pack, LanguagePackService.RequiredPack(lang));
}

public class LanguageDetectorTests
{
    [Theory]
    [InlineData("ナイス", "zh-CN", "ja-JP")]
    [InlineData("可哀想", "ja-JP", "ja-JP")]    // 한자만 — 상대 언어를 따른다
    [InlineData("开掛", "en-US", "zh-CN")]
    [InlineData("gomen", "ja-JP", "ja-JP")]      // 로마자 — 상대 언어를 따른다
    [InlineData("nice", "ko-KR", "en-US")]
    [InlineData("안녕 gg", "ja-JP", "ko-KR")]
    [InlineData("ㅋㅋ", "ja-JP", "ko-KR")]
    [InlineData("niceー", "en-US", "en-US")]
    public void DetectChat(string text, string sourceLang, string expected)
        => Assert.Equal(expected, LanguageDetector.DetectChat(text, sourceLang));

    [Theory]
    [InlineData("右から来てる", "ja-JP")]
    [InlineData("对面有人", "zh-CN")]
    [InlineData("one more squad", "en-US")]
    [InlineData("여기 핑 찍었어", "ko-KR")]
    [InlineData("Apex 하자", "ko-KR")]
    public void DetectSpeech(string text, string expected)
        => Assert.Equal(expected, LanguageDetector.DetectSpeech(text));
}

public class ChatTranslatorTests
{
    private sealed class Echo : ITranslationService
    {
        public IReadOnlyList<TranslationItem> Sent = [];
        public Task<IReadOnlyList<string>> TranslateBatchToUserAsync(IReadOnlyList<TranslationItem> items, string userLang, CancellationToken ct = default)
        {
            Sent = items;
            return Task.FromResult<IReadOnlyList<string>>(items.Select(i => "T:" + i.Text).ToList());
        }
        public Task<string> TranslateToUserAsync(string text, string sourceLang, string userLang, string? context = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> TranslateFromUserAsync(string text, string userLang, string targetLang, CancellationToken ct = default) => throw new NotSupportedException();
        public string MapLanguageCode(string bcp47) => bcp47;
    }

    [Fact]
    public async Task SkipsOwnLanguageAndNumbers_AndKeepsLinePositions()
    {
        var svc = new Echo();
        var result = await ChatTranslator.TranslateAsync(svc, ["안녕하세요", "ナイス", "12:30", "对面有人"], "ja-JP", "ko-KR");

        Assert.Equal([new(1, "T:ナイス"), new(3, "T:对面有人")], result);
        Assert.Equal([new("ナイス", "ja-JP"), new("对面有人", "ja-JP")], svc.Sent);
    }

    [Fact]
    public async Task Slang_IsReplacedOnlyForKorean()
    {
        var svc = new Echo();
        await ChatTranslator.TranslateAsync(svc, ["ok brb guys"], "en-US", "ko-KR");
        Assert.Equal("ok <x>잠깐만</x> guys", svc.Sent[0].Text);

        await ChatTranslator.TranslateAsync(svc, ["brb <3"], "en-US", "ja-JP");
        Assert.Equal("brb &lt;3", svc.Sent[0].Text);
    }

    [Fact]
    public async Task AllSlangLine_IsShownWithoutRequest()
    {
        var svc = new Echo();
        var result = await ChatTranslator.TranslateAsync(svc, ["lol"], "en-US", "ko-KR");
        Assert.Equal([new(0, "ㅋㅋ")], result);
        Assert.Empty(svc.Sent);
    }
}
