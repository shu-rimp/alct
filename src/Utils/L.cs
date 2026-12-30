using System.Collections;
using System.Globalization;
using System.Windows;

namespace AlctClient.Utils;

// UI 문구. XAML은 {DynamicResource 키}, 코드는 L.T(키)로 쓴다. 문구는 src/Locales/Strings.*.xaml에 있다.
public static class L
{
    public const string DEFAULT_LOCALE = "en";
    public static readonly string[] Locales = ["en", "ko", "ja", "zh"];  // zh = 중국어 간체

    // 번역 스레드에서도 읽으므로 ResourceDictionary를 직접 찾지 않고 복사본을 통째로 바꿔 끼운다
    private static volatile IReadOnlyDictionary<string, string> _strings = new Dictionary<string, string>();
    private static ResourceDictionary? _overlay;

    public static string Locale { get; private set; } = DEFAULT_LOCALE;

    // 코드에서 만든 문구를 다시 만들 때 쓴다. XAML의 DynamicResource는 저절로 바뀐다.
    public static event Action? LocaleChanged;

    public static string T(string key) => _strings.TryGetValue(key, out var text) ? text : key;
    public static string T(string key, params object[] args) => string.Format(FormatCulture, T(key), args);

    private static CultureInfo FormatCulture => CultureInfo.GetCultureInfo(LangOf(Locale));

    // Windows 표시 언어에 맞는 UI 언어. 지원하지 않는 언어면 영어.
    public static string FromWindows() => FromCulture(CultureInfo.CurrentUICulture);

    internal static string FromCulture(CultureInfo culture) =>
        Array.Find(Locales, l => l == culture.TwoLetterISOLanguageName) ?? DEFAULT_LOCALE;

    // UI 언어에 해당하는 번역 언어 — 새 사용자의 내 언어 기본값
    public static string LangOf(string locale) => locale switch
    {
        "ko" => "ko-KR",
        "ja" => "ja-JP",
        "zh" => "zh-CN",
        _    => "en-US",
    };

    public static void SetLocale(string locale)
    {
        Locale = Locales.Contains(locale) ? locale : DEFAULT_LOCALE;

        var app = Application.Current;
        var strings = Load(DEFAULT_LOCALE);
        var overlay = Load(Locale);
        // 같은 한자도 언어마다 모양이 달라 UI 언어에 맞는 글꼴을 쓴다
        overlay["UiFont"] = Locale switch
        {
            "ja" => new WpfFontFamily("Yu Gothic UI, Meiryo"),
            "zh" => new WpfFontFamily("Microsoft YaHei UI, Microsoft YaHei"),
            _    => WpfSystemFonts.MessageFontFamily,
        };

        _strings = strings.Cast<DictionaryEntry>().Concat(overlay.Cast<DictionaryEntry>())
            .Where(e => e.Value is string)
            .GroupBy(e => (string)e.Key)
            .ToDictionary(g => g.Key, g => (string)g.Last().Value!);

        // 새 언어를 먼저 얹고 옛 언어를 뺀다 — 그 사이 영어가 비치지 않게
        var merged = app.Resources.MergedDictionaries;
        merged.Add(overlay);
        if (_overlay is not null) merged.Remove(_overlay);
        _overlay = overlay;
        LocaleChanged?.Invoke();
    }

    private static ResourceDictionary Load(string locale) =>
        new() { Source = new Uri($"pack://application:,,,/ALCT;component/Locales/Strings.{locale}.xaml") };
}
