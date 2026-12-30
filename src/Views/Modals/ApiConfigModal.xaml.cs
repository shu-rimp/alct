using AlctClient.Core;
using AlctClient.Utils;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace AlctClient.Views.Modals;

file record GuideStep(string Number, string Text);

public partial class ApiConfigModal : Window
{
    private enum KeyState { None, Testing, Valid, Invalid, NetworkError }

    private static readonly HttpClient _validationHttp = new() { Timeout = TimeSpan.FromSeconds(10) };

    public string DeepLApiKey   { get; private set; }
    public string GeminiApiKey  { get; private set; }
    public string LangblyApiKey { get; private set; }
    public string MyMemoryEmail { get; private set; }

    private TranslationEngine? _currentEngine;  // null → 첫 SelectEngine 호출 시 이전 값 저장 건너뜀
    private bool _suppressReset;
    private KeyState _deeplState   = KeyState.None;
    private KeyState _geminiState  = KeyState.None;
    private KeyState _langblyState = KeyState.None;
    private (long count, long limit)? _deeplUsage;
    private bool _deeplUsageFetched;  // 모달 열려있는 동안 탭 전환마다 재조회하지 않도록 캐시

    private static string DeepLGuideUrl            => $"https://www.deepl.com/{L.Locale}";
    private static readonly string GeminiGuideUrl  = "https://aistudio.google.com/app/apikey";
    private static readonly string GeminiUsageUrl  = "https://aistudio.google.com/rate-limit";
    private static readonly string LangblyGuideUrl = "https://langbly.com/signup";
    private static readonly string LangblyUsageUrl = "https://langbly.com/dashboard";
    // 번역 서비스 데이터 사용에 대한 전체 내용 — 현재는 GitHub의 개인정보 처리방침(PRIVACY.md) 데이터 사용 섹션. 홈페이지 생기면 교체.
    private static readonly string TermsUrl = "https://github.com/shu-rimp/alct/blob/main/PRIVACY.md#3-번역-서비스의-데이터-사용";

    public ApiConfigModal(string deepLKey, string geminiKey, string langblyKey, string myMemoryEmail,
        TranslationEngine initialEngine = TranslationEngine.MyMemory)
    {
        InitializeComponent();
        DeepLApiKey   = deepLKey;
        GeminiApiKey  = geminiKey;
        LangblyApiKey = langblyKey;
        MyMemoryEmail = myMemoryEmail;
        _deeplState   = string.IsNullOrEmpty(deepLKey)   ? KeyState.None : KeyState.Valid;
        _geminiState  = string.IsNullOrEmpty(geminiKey)  ? KeyState.None : KeyState.Valid;
        _langblyState = string.IsNullOrEmpty(langblyKey) ? KeyState.None : KeyState.Valid;
        Loaded += (_, _) => SelectEngine(initialEngine);
    }

    private void SelectEngine(TranslationEngine engine)
    {
        if (_currentEngine == TranslationEngine.MyMemory)     MyMemoryEmail = EmailBox.Text.Trim();
        else if (_currentEngine == TranslationEngine.DeepL)   DeepLApiKey   = ApiKeyBox.Password;
        else if (_currentEngine == TranslationEngine.Gemini)  GeminiApiKey  = ApiKeyBox.Password;
        else if (_currentEngine == TranslationEngine.Langbly) LangblyApiKey = ApiKeyBox.Password;

        _currentEngine = engine;

        SidebarMyMemory.Style = (Style)Resources[engine == TranslationEngine.MyMemory ? "SidebarItemActive" : "SidebarItem"];
        SidebarDeepL.Style    = (Style)Resources[engine == TranslationEngine.DeepL    ? "SidebarItemActive" : "SidebarItem"];
        SidebarGemini.Style   = (Style)Resources[engine == TranslationEngine.Gemini   ? "SidebarItemActive" : "SidebarItem"];

        _suppressReset = true;

        // 기본: 키(PasswordBox) 입력 레이아웃 — MyMemory 분기에서 이메일 레이아웃으로 덮어씀
        ApiKeyBox.Visibility     = Visibility.Visible;
        EmailBox.Visibility      = Visibility.Collapsed;
        KeyShareNotice.Visibility = Visibility.Visible;
        GuideLinkBtn.Visibility  = Visibility.Visible;
        ApiKeyPlaceholder.Text   = L.T("Engine.PastePlaceholder");

        if (engine == TranslationEngine.MyMemory)
        {
            KeyLabel.Text            = L.T("Engine.MyMemoryLabel");
            EmailBox.Text            = MyMemoryEmail;
            ApiKeyBox.Visibility     = Visibility.Collapsed;
            EmailBox.Visibility      = Visibility.Visible;
            KeyShareNotice.Visibility = Visibility.Collapsed;
            KeyValidLabel.Visibility = Visibility.Collapsed;
            GuideLinkBtn.Visibility  = Visibility.Collapsed;
            UsageLinkBtn.Visibility  = Visibility.Collapsed;
            UsageHint.Visibility     = Visibility.Collapsed;
            ApiKeyPlaceholder.Text   = "you@example.com";
            GuideTitle.Text          = L.T("Engine.MyMemoryGuide");
            GuideSteps.ItemsSource = new[]
            {
                new GuideStep("•", L.T("Engine.MyMemoryStep1")),
                new GuideStep("•", L.T("Engine.MyMemoryStep2")),
            };
            WarnBox.Visibility = Visibility.Collapsed;
        }
        else if (engine == TranslationEngine.DeepL)
        {
            KeyLabel.Text        = L.T("Engine.DeepLLabel");
            ApiKeyBox.Password   = DeepLApiKey;
            GuideTitle.Text      = L.T("Engine.FreeKeyGuide");
            GuideLinkBtn.Content = L.T("Engine.DeepLLink");
            GuideSteps.ItemsSource = new[]
            {
                new GuideStep("1", L.T("Engine.DeepLStep1")),
                new GuideStep("2", L.T("Engine.DeepLStep2")),
                new GuideStep("3", L.T("Engine.DeepLStep3")),
                new GuideStep("4", L.T("Engine.CopyPasteStep")),
            };
            WarnText.Text = L.T("Engine.DeepLWarning");
            WarnBox.Visibility = Visibility.Visible;
            UsageLinkBtn.Visibility = Visibility.Collapsed;  // DeepL은 모달 내 사용량 게이지로 대체 
            UsageHint.Visibility = Visibility.Collapsed;
        }
        else if (engine == TranslationEngine.Gemini)
        {
            KeyLabel.Text        = L.T("Engine.GeminiLabel");
            ApiKeyBox.Password   = GeminiApiKey;
            GuideTitle.Text      = L.T("Engine.FreeKeyGuide");
            GuideLinkBtn.Content = L.T("Engine.GeminiLink");
            UsageLinkBtn.Content = L.T("Engine.GeminiUsageLink");
            UsageLinkBtn.Visibility = Visibility.Visible;
            GuideSteps.ItemsSource = new[]
            {
                new GuideStep("1", L.T("Engine.GeminiStep1")),
                new GuideStep("2", L.T("Engine.GeminiStep2")),
                new GuideStep("3", L.T("Engine.GeminiStep3")),
                new GuideStep("4", L.T("Engine.CopyPasteStep")),
            };
            UsageHint.Guide = L.T("Engine.GeminiUsageHint");
            UsageHint.Visibility = Visibility.Visible;
            WarnBox.Visibility = Visibility.Collapsed;
        }
        else
        {
            KeyLabel.Text        = L.T("Engine.LangblyLabel");
            ApiKeyBox.Password   = LangblyApiKey;
            GuideTitle.Text      = L.T("Engine.KeyGuide");
            GuideLinkBtn.Content = L.T("Engine.LangblyLink");
            UsageLinkBtn.Content = L.T("Engine.LangblyUsageLink");
            UsageLinkBtn.Visibility = Visibility.Visible;
            GuideSteps.ItemsSource = new[]
            {
                new GuideStep("1", L.T("Engine.LangblyStep1")),
                new GuideStep("2", L.T("Engine.LangblyStep2")),
                new GuideStep("3", L.T("Engine.LangblyStep3")),
                new GuideStep("4", L.T("Engine.CopyPasteStep")),
            };
            WarnText.Text = L.T("Engine.LangblyWarning");
            WarnBox.Visibility = Visibility.Visible;
            UsageHint.Visibility = Visibility.Collapsed;
        }
        _suppressReset = false;

        UpdateKeyUi();
        UpdateDots();
        if (engine != TranslationEngine.MyMemory)  // MyMemory는 이메일이라 키 검증 상태 표시 없음
            ApplyKeyState(engine switch
            {
                TranslationEngine.DeepL  => _deeplState,
                TranslationEngine.Gemini => _geminiState,
                _                        => _langblyState,
            });

        if (engine == TranslationEngine.DeepL) _ = RefreshDeepLUsageAsync(ApiKeyBox.Password);
        else UsageBox.Visibility = Visibility.Collapsed;
    }

    private void UpdateKeyUi()
    {
        var hasInput = _currentEngine == TranslationEngine.MyMemory
            ? !string.IsNullOrEmpty(EmailBox.Text)
            : !string.IsNullOrEmpty(ApiKeyBox.Password);
        ApiKeyPlaceholder.Visibility = hasInput ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplyKeyState(KeyState state)
    {
        if (_currentEngine == TranslationEngine.DeepL)        _deeplState   = state;
        else if (_currentEngine == TranslationEngine.Gemini)  _geminiState  = state;
        else                                                  _langblyState = state;

        switch (state)
        {
            case KeyState.None:
                KeyValidLabel.Visibility = Visibility.Collapsed;
                break;
            case KeyState.Testing:
                KeyValidLabel.Visibility = Visibility.Visible;
                KeyValidLabel.Text       = L.T("Engine.KeyChecking");
                KeyValidLabel.Foreground = (WpfBrushBase)FindResource("TextSecondaryBrush");
                break;
            case KeyState.Valid:
                KeyValidLabel.Visibility = Visibility.Visible;
                KeyValidLabel.Text       = L.T("Engine.KeyValid");
                KeyValidLabel.Foreground = new WpfBrush(WpfColor.FromRgb(0x4a, 0xde, 0x80));
                break;
            case KeyState.Invalid:
                KeyValidLabel.Visibility = Visibility.Visible;
                KeyValidLabel.Text       = L.T("Engine.KeyInvalid");
                KeyValidLabel.Foreground = (WpfBrushBase)FindResource("TextWarnBrush");
                break;
            case KeyState.NetworkError:
                KeyValidLabel.Visibility = Visibility.Visible;
                KeyValidLabel.Text       = L.T("Engine.KeyError");
                KeyValidLabel.Foreground = (WpfBrushBase)FindResource("TextWarnBrush");
                break;
        }

        SaveBtn.IsEnabled =
            _deeplState   is not (KeyState.Invalid or KeyState.NetworkError) &&
            _geminiState  is not (KeyState.Invalid or KeyState.NetworkError) &&
            _langblyState is not (KeyState.Invalid or KeyState.NetworkError);
    }

    private void UpdateDots()
    {
        DotDeepL.Visibility  = _deeplState  == KeyState.Valid ? Visibility.Visible : Visibility.Collapsed;
        DotGemini.Visibility = _geminiState == KeyState.Valid ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSelectMyMemory(object sender, RoutedEventArgs e) => SelectEngine(TranslationEngine.MyMemory);
    private void OnSelectDeepL(object sender, RoutedEventArgs e)   => SelectEngine(TranslationEngine.DeepL);
    private void OnSelectGemini(object sender, RoutedEventArgs e)  => SelectEngine(TranslationEngine.Gemini);
    private void OnSelectLangbly(object sender, RoutedEventArgs e) => SelectEngine(TranslationEngine.Langbly);

    // MyMemory 이메일은 검증 API가 없어 입력값만 갱신 (placeholder 토글)
    private void OnEmailChanged(object sender, TextChangedEventArgs e) => UpdateKeyUi();

    private void OnApiKeyPasswordChanged(object sender, RoutedEventArgs e)
    {
        UpdateKeyUi();
        if (_suppressReset) return;
        ApplyKeyState(KeyState.None);
        if (_currentEngine == TranslationEngine.DeepL)
        {
            _deeplUsageFetched = false;
            UsageBox.Visibility = Visibility.Collapsed;
        }
    }

    private async void OnPaste(object sender, RoutedEventArgs e)
    {
        if (!System.Windows.Clipboard.ContainsText()) return;
        var key = System.Windows.Clipboard.GetText().Trim();
        if (string.IsNullOrEmpty(key)) return;

        if (_currentEngine == TranslationEngine.MyMemory)  // 이메일은 검증 없이 입력만(형식 체크는 MyMemoryTranslationService.cs 에서 하므로 잘못된 쿼리문이 서비스 API로 나가지 않는다.)
        {
            EmailBox.Text = key;
            return;
        }

        _suppressReset = true;
        ApiKeyBox.Password = key;
        _suppressReset = false;
        UpdateKeyUi();

        if (!IsAscii(key)) { ApplyKeyState(KeyState.Invalid); return; }

        ApplyKeyState(KeyState.Testing);
        try
        {
            var valid = _currentEngine switch
            {
                TranslationEngine.DeepL  => await ValidateDeepLAsync(key),
                TranslationEngine.Gemini => await ValidateGeminiAsync(key),
                _                        => await ValidateLangblyAsync(key),
            };

            ApplyKeyState(valid ? KeyState.Valid : KeyState.Invalid);
            if (valid && _currentEngine == TranslationEngine.Langbly)
                _ = ApplyLangblySpendingCapAsync(key);
        }
        catch
        {
            ApplyKeyState(KeyState.NetworkError);
        }
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        if (_currentEngine == TranslationEngine.MyMemory) EmailBox.Text = string.Empty;
        else ApiKeyBox.Password = string.Empty;
    }

    private static bool IsAscii(string s) => s.All(c => c < 128);

    // 검증과 사용량 조회가 같은 /v2/usage 엔드포인트 — 한 번의 호출로 둘 다 처리
    private async Task<bool> ValidateDeepLAsync(string apiKey)
    {
        _deeplUsage = await FetchDeepLUsageAsync(apiKey);
        _deeplUsageFetched = _deeplUsage is not null;
        ShowDeepLUsage(_deeplUsage);
        return _deeplUsage is not null;
    }

    private async Task RefreshDeepLUsageAsync(string apiKey)
    {
        if (string.IsNullOrEmpty(apiKey)) { ShowDeepLUsage(null); return; }
        if (!_deeplUsageFetched)
        {
            try
            {
                _deeplUsage = await FetchDeepLUsageAsync(apiKey);
                _deeplUsageFetched = _deeplUsage is not null;
            }
            catch { _deeplUsage = null; }
        }
        ShowDeepLUsage(_deeplUsage);
    }

    private void ShowDeepLUsage((long count, long limit)? usage)
    {
        if (_currentEngine != TranslationEngine.DeepL || usage is not { limit: > 0 })
        {
            UsageBox.Visibility = Visibility.Collapsed;
            return;
        }
        var (count, limit) = usage.Value;
        var ratio = Math.Clamp((double)count / limit, 0, 1);
        UsageText.Text = L.T("Engine.UsageValue", count, limit, ratio);
        UsageFillCol.Width = new GridLength(ratio, GridUnitType.Star);
        UsageRestCol.Width = new GridLength(1 - ratio, GridUnitType.Star);
        UsageFill.Background = new WpfBrush(ratio switch
        {
            >= 0.95 => WpfColor.FromRgb(0xef, 0x44, 0x44),
            >= 0.80 => WpfColor.FromRgb(0xF0, 0xA8, 0x68),
            _       => WpfColor.FromRgb(0x4a, 0xde, 0x80),
        });
        UsageBox.Visibility = Visibility.Visible;
    }

    private static async Task<(long count, long limit)?> FetchDeepLUsageAsync(string apiKey)
    {
        var baseUrl = apiKey.EndsWith(":fx")
            ? "https://api-free.deepl.com/v2/usage"
            : "https://api.deepl.com/v2/usage";

        using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl);
        request.Headers.Add("Authorization", $"DeepL-Auth-Key {apiKey}");
        var response = await _validationHttp.SendAsync(request);
        if (!response.IsSuccessStatusCode) return null;

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return (doc.RootElement.GetProperty("character_count").GetInt64(),
                doc.RootElement.GetProperty("character_limit").GetInt64());
    }

    private static async Task<bool> ValidateGeminiAsync(string apiKey)
    {
        var url = GeminiTranslationService.GenerateContentEndpoint;
        var payload = new
        {
            contents = new[] { new { parts = new[] { new { text = "hi" } } } },
            generationConfig = new { maxOutputTokens = 1 },
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(payload),
        };
        request.Headers.Add("x-goog-api-key", apiKey);  
        var response = await _validationHttp.SendAsync(request);
        return response.IsSuccessStatusCode;
    }

    private void OnOpenGuideLink(object sender, RoutedEventArgs e)
    {
        var url = _currentEngine switch
        {
            TranslationEngine.DeepL  => DeepLGuideUrl,
            TranslationEngine.Gemini => GeminiGuideUrl,
            _                        => LangblyGuideUrl,
        };
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void OnOpenUsageLink(object sender, RoutedEventArgs e)
    {
        var url = _currentEngine == TranslationEngine.Gemini ? GeminiUsageUrl : LangblyUsageUrl;
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void OnOpenTerms(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(TermsUrl) { UseShellExecute = true });

    private void OnSave(object sender, RoutedEventArgs e)
    {
        SaveCurrent();
        DialogResult = true;
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private static async Task<bool> ValidateLangblyAsync(string apiKey)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            "https://api.langbly.com/v2/account/spending-limit");
        request.Headers.Add("X-API-Key", apiKey);
        var response = await _validationHttp.SendAsync(request);
        return response.IsSuccessStatusCode;
    }

    private static async Task ApplyLangblySpendingCapAsync(string apiKey)
    {
        try
        {
            var payload = new { limitDollars = 0, limitCents = 0 };
            using var request = new HttpRequestMessage(HttpMethod.Put,
                "https://api.langbly.com/v2/account/spending-limit")
            {
                Content = JsonContent.Create(payload),
            };
            request.Headers.Add("X-API-Key", apiKey);
            await _validationHttp.SendAsync(request);
        }
        catch (Exception ex) { Logger.Error("LangblySpendingCap", ex); }  // 상한 0이 실제로 먹히지 않을때, 현재 langbly는 노출하지 않고 있으니 나중에 확인 필요.
    }

    private void SaveCurrent()
    {
        if (_currentEngine == TranslationEngine.MyMemory)     MyMemoryEmail = EmailBox.Text.Trim();
        else if (_currentEngine == TranslationEngine.DeepL)   DeepLApiKey   = ApiKeyBox.Password;
        else if (_currentEngine == TranslationEngine.Gemini)  GeminiApiKey  = ApiKeyBox.Password;
        else                                                  LangblyApiKey = ApiKeyBox.Password;
    }
}
