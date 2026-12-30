using AlctClient.Core;
using AlctClient.Utils;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace AlctClient.Tests;

public class LocalizationTests
{
    private static readonly string SourceDir = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "src"));
    private static string ThisFile([CallerFilePath] string path = "") => path;

    private static Dictionary<string, string> Strings(string locale)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return XDocument.Load(Path.Combine(SourceDir, "Locales", $"Strings.{locale}.xaml")).Root!.Elements()
            .ToDictionary(e => e.Attribute(x + "Key")!.Value, e => e.Value);
    }

    private static IEnumerable<(string Path, string Text)> Sources(string pattern) =>
        Directory.EnumerateFiles(SourceDir, pattern, SearchOption.AllDirectories)
            .Where(p => !Regex.IsMatch(p, @"[\\/](obj|bin|Locales)[\\/]"))
            .Select(p => (p, File.ReadAllText(p)));

    private static string[] Placeholders(string text) =>
        Regex.Matches(text, @"\{\d[^}]*\}").Select(m => m.Value).Order().ToArray();

    [Theory]
    [InlineData("ko")]
    [InlineData("ja")]
    [InlineData("zh")]
    public void EveryLocale_HasTheSameKeysAndPlaceholders(string locale)
    {
        var en = Strings("en");
        var other = Strings(locale);

        Assert.Equal(en.Keys.Order(), other.Keys.Order());
        Assert.All(en, e => Assert.Equal(Placeholders(e.Value), Placeholders(other[e.Key])));
        Assert.All(other, e => Assert.False(string.IsNullOrWhiteSpace(e.Value), e.Key));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ja")]
    [InlineData("zh")]
    public void OtherLocales_ContainNoHangul(string locale)
        => Assert.All(Strings(locale), e => Assert.False(Regex.IsMatch(e.Value, "[가-힣]"), e.Key));

    [Fact]
    public void EveryKeyUsedInSource_Exists()
    {
        var keys = Strings("en").Keys.ToHashSet();
        var inXaml = Sources("*.xaml").SelectMany(f => Regex.Matches(f.Text, @"\{DynamicResource ([A-Z]\w+\.[\w-]+)\}"));
        var inCode = Sources("*.cs").SelectMany(f => Regex.Matches(f.Text, @"L\.T\(""([^""]+)""[,)]"));
        var used = inXaml.Concat(inCode).Select(m => m.Groups[1].Value).Distinct().ToList();

        Assert.True(used.Count > 100);
        Assert.Equal([], used.Except(keys));

        // 이름을 조합해 만드는 키
        Assert.All(Enum.GetNames<QuotaKind>(), k => Assert.Contains("Quota." + k, keys));
        Assert.All(["ja-JP", "zh-CN", "ko-KR", "en-US"], l => Assert.Contains("Pack." + LanguagePackService.RequiredPack(l), keys));
    }

    [Fact]
    public void Xaml_HasNoHardcodedKorean()
    {
        var hardcoded = Sources("*.xaml")
            .Select(f => (f.Path, Text: Regex.Replace(f.Text, "<!--.*?-->", "", RegexOptions.Singleline)
                .Replace("Content=\"한국어\"", "")))  // UI 언어 선택지의 이름은 번역하지 않는다
            .Where(f => Regex.IsMatch(f.Text, "[가-힣]"))
            .Select(f => f.Path);
        Assert.Empty(hardcoded);
    }

    [Theory]
    [InlineData("ko-KR", "ko")]
    [InlineData("ja-JP", "ja")]
    [InlineData("zh-CN", "zh")]
    [InlineData("zh-TW", "zh")]
    [InlineData("en-GB", "en")]
    [InlineData("fr-FR", "en")]
    public void WindowsLanguage_PicksTheUiLanguage(string culture, string expected)
        => Assert.Equal(expected, L.FromCulture(CultureInfo.GetCultureInfo(culture)));

    [Fact]
    public void ExistingUsers_KeepKoreanUi()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("""{ "OnboardingComplete": true }""")!;
        settings.Migrate();
        Assert.Equal("ko", settings.UiLanguage);
        Assert.Equal("ko-KR", settings.UserLang);
    }

    // 새 사용자가 고른 언어가 다음 실행에서 한국어로 바뀌면 안 된다
    [Fact]
    public void NewUsers_KeepTheirLanguage_AfterRestart()
    {
        var settings = new UserSettings();
        settings.ChooseUiLanguage("en");
        settings.CompleteOnboarding();

        var reloaded = JsonSerializer.Deserialize<UserSettings>(JsonSerializer.Serialize(settings))!;
        reloaded.Migrate();

        Assert.Equal("en", reloaded.UiLanguage);
        Assert.Equal("en-US", reloaded.UserLang);
        Assert.Equal("ja-JP", reloaded.SourceLang);
    }

    [Fact]
    public void ChoosingUiLanguage_NeverLeavesBothLanguagesTheSame()
    {
        var settings = new UserSettings();
        settings.ChooseUiLanguage("ja");
        Assert.Equal(("ja-JP", "en-US"), (settings.EffectiveUserLang, settings.SourceLang));

        settings.ChooseUiLanguage("en");
        Assert.Equal(("en-US", "ja-JP"), (settings.EffectiveUserLang, settings.SourceLang));
    }

    [Theory]
    [InlineData("ko", "한국어 노트")]
    [InlineData("ja", "日本語")]
    [InlineData("zh", "English")]  // 그 언어 노트가 없으면 영어
    public void UpdateNotes_FollowTheUiLanguage(string locale, string expected)
    {
        using var doc = JsonDocument.Parse("""{ "release_notes": "한국어 노트", "release_notes_i18n": { "en": "English", "ja": "日本語" } }""");
        Assert.Equal(expected, UpdateChecker.SelectNotes(doc.RootElement, locale));
    }

    [Fact]
    public void UpdateNotes_FallBackToKorean_WhenServerHasNoOthers()
    {
        using var doc = JsonDocument.Parse("""{ "release_notes": "한국어 노트" }""");
        Assert.Equal("한국어 노트", UpdateChecker.SelectNotes(doc.RootElement, "en"));
    }
}
