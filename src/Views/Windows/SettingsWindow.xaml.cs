using AlctClient.Core;
using AlctClient.Utils;
using AlctClient.Views.Modals;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace AlctClient.Views.Windows;

public partial class SettingsWindow : Window
{
    public event Action<string>? SourceLangChanged;
    public event Action<string>? UserLangChanged;
    public event Action<string>? UiLanguageChanged;
    public event Action<bool>? CaptionModeChanged;
    public event Action<bool>? AutoDetectChanged;
    public event Action<string>? DeepLApiKeyChanged;
    public event Action<string>? GeminiApiKeyChanged;
    public event Action<string>? LangblyApiKeyChanged;
    public event Action<string>? MyMemoryEmailChanged;
    public event Action<TranslationEngine>? VoiceEngineChanged;
    public event Action<TranslationEngine>? TextEngineChanged;
    public event Action<int>? MonitorIndexChanged;
    public event Action<bool>? ShowLanguageOverlayChanged;
    public event Action<int>? ChatHideSecondsChanged;
    public event Action? OverlayPositionEditRequested;
    public event Action? ChangeCaptureHotkeyRequested;
    public event Action? ChangeInputHotkeyRequested;
    public event Action? SetCaptureRegionRequested;
    public event Action? ReplayOnboardingRequested;
    public event Action<bool>? CaptureRegionModeChanged; // true = 직접 지정

    private bool _allowClose;
    private bool _ocrSupportsKorean = true;  // 엔진 로드가 끝나면 갱신된다
    private bool _liveCaptionsSupported = true;
    private bool _autoDetect;
    private AutoCaptionStatus _autoStatus;
    private bool _suppressSourceEvent;
    private bool _suppressMonitorEvent;
    private bool _suppressChatHideEvent;
    private string _deepLApiKey   = string.Empty;
    private string _geminiApiKey  = string.Empty;
    private string _langblyApiKey = string.Empty;
    private string _myMemoryEmail = string.Empty;

    public string SourceLang
    {
        get
        {
            var selected = SourceLangCombo.SelectedItem as ComboBoxItem;
            return selected?.Tag as string ?? "ja-JP";
        }
    }

    public string UserLang => (UserLangCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "ko-KR";

    public string DeepLApiKey => _deepLApiKey;
    public string MyMemoryEmail => _myMemoryEmail;

    public TranslationEngine SelectedVoiceEngine =>
        TranslationEngineFactory.Parse((VoiceEngineCombo.SelectedItem as ComboBoxItem)?.Tag as string);

    public TranslationEngine SelectedTextEngine =>
        TranslationEngineFactory.Parse((TextEngineCombo.SelectedItem as ComboBoxItem)?.Tag as string);

    public SettingsWindow()
    {
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 20);  // 작은 화면이나 높은 배율에서 넘치지 않게
        InitGuide();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SetWindowIcon();
        LoadMonitors();
        L.LocaleChanged += RefreshTexts;
        _ = LoadWordmarkAsync();
    }

    private void SetWindowIcon()
    {
        var resource = Application.GetResourceStream(new Uri("pack://application:,,,/assets/alct.ico"));
        if (resource is null) return;
        using var icon = new System.Drawing.Icon(resource.Stream);
        Icon = Imaging.CreateBitmapSourceFromHIcon(
            icon.Handle,
            Int32Rect.Empty,
            System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
    }

    private async Task LoadWordmarkAsync()
    {
        var image = await AssetCache.GetImageAsync("alct-wordmark.png");
        if (image is not null) WordmarkImage.Source = image;
    }

    // 코드에서 만든 문구를 새 언어로 다시 만든다
    private void RefreshTexts()
    {
        var selected = MonitorCombo.SelectedIndex;
        LoadMonitors();
        SetMonitorIndex(selected);
        UpdateLanguageWarning();
        ShowGuideTexts();
    }

    private void LoadMonitors()
    {
        _suppressMonitorEvent = true;
        MonitorCombo.Items.Clear();
        var screens = System.Windows.Forms.Screen.AllScreens
            .OrderBy(s => s.Bounds.Left)
            .ThenBy(s => s.Bounds.Top)
            .ToArray();
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            var label = L.T("Settings.MonitorItem", i + 1, s.Bounds.Width, s.Bounds.Height) +
                        (s.Primary ? " " + L.T("Settings.MonitorPrimary") : "");
            MonitorCombo.Items.Add(new ComboBoxItem { Content = label });
        }
        if (MonitorCombo.Items.Count > 0)
            MonitorCombo.SelectedIndex = 0;
        _suppressMonitorEvent = false;
    }

    // ── 외부에서 초기값 설정 ──

    public void SetDeepLApiKey(string key)
    {
        _deepLApiKey = key;
        UpdateApiKeyWarnings();
    }

    public void SetGeminiApiKey(string key)
    {
        _geminiApiKey = key;
        UpdateApiKeyWarnings();
    }

    public void SetLangblyApiKey(string key)
    {
        _langblyApiKey = key;
        UpdateApiKeyWarnings();
    }

    public void SetMyMemoryEmail(string email) => _myMemoryEmail = email;

    public void SetSourceLang(string lang) => SelectByTag(SourceLangCombo, lang);
    public void SetUserLang(string lang)   => SelectByTag(UserLangCombo, lang);
    public void SetUiLanguage(string locale) => SelectByTag(UiLangCombo, locale);

    private static void SelectByTag(WpfComboBox combo, string tag)
    {
        if (combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == tag) is { } item)
            combo.SelectedItem = item;
    }

    public void SetOcrSupportsKorean(bool supported)
    {
        _ocrSupportsKorean = supported;
        UpdateLanguageWarning();
    }

    public void SetCaptionMode(bool enabled) => CaptionMonitorToggle.IsChecked = enabled;

    // Live Captions가 없는 Windows에서도 자동 감지로는 음성 번역을 쓸 수 있다
    public void SetLiveCaptionsSupported(bool supported)
    {
        _liveCaptionsSupported = supported;
        UpdateVoiceCard();
        if (!CaptionMonitorToggle.IsEnabled) CaptionMonitorToggle.IsChecked = false;
    }

    public void SetAutoDetect(bool autoDetect)
    {
        _autoDetect = autoDetect;
        _suppressSourceEvent = true;
        (autoDetect ? RadioSourceAuto : RadioSourceManual).IsChecked = true;
        _suppressSourceEvent = false;
        UpdateVoiceCard();
        UpdateApiKeyWarnings();
    }

    public void SetAutoCaptionStatus(AutoCaptionStatus status)
    {
        _autoStatus = status;
        UpdateVoiceCard();
    }

    private void UpdateVoiceCard()
    {
        RadioSourceManual.IsEnabled = _liveCaptionsSupported;
        CaptionMonitorToggle.IsEnabled = _liveCaptionsSupported || _autoDetect;
        VoiceEngineCombo.Visibility = _autoDetect ? Visibility.Collapsed : Visibility.Visible;
        VoiceEngineFixed.Visibility = _autoDetect ? Visibility.Visible : Visibility.Collapsed;
        AutoLangsHint.Visibility    = _autoDetect ? Visibility.Visible : Visibility.Collapsed;

        // 키가 없다는 안내는 고르는 곳 바로 아래에 따로 있다
        var hint = !_autoDetect && !_liveCaptionsSupported ? "Settings.VoiceUnsupported" : _autoStatus switch
        {
            AutoCaptionStatus.Sending  => "AutoStatus.SendingTip",
            AutoCaptionStatus.Retrying => "AutoStatus.RetryingTip",
            _                          => null,
        };
        VoiceHintText.Visibility = hint is null ? Visibility.Collapsed : Visibility.Visible;
        if (hint is not null) VoiceHintText.SetResourceReference(TextBlock.TextProperty, hint);
    }

    public void SetShowLanguageOverlay(bool show) => ShowLangOverlayToggle.IsChecked = show;

    public void SetChatHideSeconds(int seconds)
    {
        _suppressChatHideEvent = true;
        foreach (ComboBoxItem item in ChatHideCombo.Items)
        {
            if (int.TryParse(item.Tag as string, out var s) && s == seconds)
            {
                ChatHideCombo.SelectedItem = item;
                break;
            }
        }
        _suppressChatHideEvent = false;
    }

    public void SetMonitorIndex(int index)
    {
        _suppressMonitorEvent = true;
        if (index >= 0 && index < MonitorCombo.Items.Count)
            MonitorCombo.SelectedIndex = index;
        _suppressMonitorEvent = false;
    }

    public void SetCaptureRegionMode(bool isCustom)
    {
        if (isCustom) RadioCaptureCustom.IsChecked = true;
        else RadioCaptureAuto.IsChecked = true;
    }

    public void SetCaptureHotkeyLabel(string text) { CaptureHotkeyLabel.Text = text; ShowGuideTexts(); }
    public void SetInputHotkeyLabel(string text)   { InputHotkeyLabel.Text   = text; ShowGuideTexts(); }

    public void SetVoiceEngine(TranslationEngine engine) => VoiceEngineCombo.SelectedIndex = EngineToComboIndex(engine);

    public void SetTextEngine(TranslationEngine engine) => TextEngineCombo.SelectedIndex = EngineToComboIndex(engine);

    // ComboBox 항목 순서(MyMemory, DeepL, Gemini, [GeminiLive])에 대응. GeminiLive는 음성 콤보에만 존재.
    private static int EngineToComboIndex(TranslationEngine engine) => engine switch
    {
        TranslationEngine.DeepL      => 1,
        TranslationEngine.Gemini     => 2,
        TranslationEngine.GeminiLive => 3,
        _                            => 0,
    };

    internal void AllowClose() => _allowClose = true;

    // ── 탭 전환 ──

    private void SetActiveTab(int index)
    {
        TabTranslationBtn.Style = (Style)Resources["TabButtonInactive"];
        TabHotkeyBtn.Style     = (Style)Resources["TabButtonInactive"];
        TabScreenBtn.Style     = (Style)Resources["TabButtonInactive"];
        TabHelpBtn.Style       = (Style)Resources["TabButtonInactive"];
        PanelTranslation.Visibility = Visibility.Collapsed;
        PanelHotkey.Visibility      = Visibility.Collapsed;
        PanelScreen.Visibility      = Visibility.Collapsed;
        PanelHelp.Visibility        = Visibility.Collapsed;

        switch (index)
        {
            case 0:
                TabTranslationBtn.Style = (Style)Resources["TabButtonActive"];
                PanelTranslation.Visibility = Visibility.Visible;
                break;
            case 1:
                TabHotkeyBtn.Style = (Style)Resources["TabButtonActive"];
                PanelHotkey.Visibility = Visibility.Visible;
                break;
            case 2:
                TabScreenBtn.Style = (Style)Resources["TabButtonActive"];
                PanelScreen.Visibility = Visibility.Visible;
                break;
            case 3:
                TabHelpBtn.Style = (Style)Resources["TabButtonActive"];
                PanelHelp.Visibility = Visibility.Visible;
                break;
        }

    }

    private void OnTabTranslation(object sender, RoutedEventArgs e) => SetActiveTab(0);
    private void OnTabHotkey(object sender, RoutedEventArgs e)      => SetActiveTab(1);
    private void OnTabScreen(object sender, RoutedEventArgs e)      => SetActiveTab(2);
    private void OnTabHelp(object sender, RoutedEventArgs e)        => SetActiveTab(3);

    // ── 이벤트 핸들러 ──

    private void OnSourceLangChanged(object sender, SelectionChangedEventArgs e)
    {
        SourceLangChanged?.Invoke(SourceLang);
        UpdateLanguageWarning();
    }

    private void OnUserLangChanged(object sender, SelectionChangedEventArgs e)
    {
        UserLangChanged?.Invoke(UserLang);
        UpdateLanguageWarning();
    }

    private void OnUiLangChanged(object sender, SelectionChangedEventArgs e)
    {
        if ((UiLangCombo.SelectedItem as ComboBoxItem)?.Tag is string locale) UiLanguageChanged?.Invoke(locale);
    }

    private void UpdateLanguageWarning()
    {
        if (UserLangCombo is null || LanguageWarning is null) return;  // XAML 로드 중

        var warning =
            SourceLang == UserLang ? L.T("Settings.SameLangWarning")
            : SourceLang == "ko-KR" && !_ocrSupportsKorean ? L.T("Settings.KoreanOcrWarning")
            : null;
        LanguageWarning.Text = warning ?? "";
        LanguageWarning.Visibility = warning is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnVoiceEngineChanged(object sender, SelectionChangedEventArgs e)
    {
        VoiceEngineChanged?.Invoke(SelectedVoiceEngine);
        UpdateApiKeyWarnings();
    }

    private void OnTextEngineChanged(object sender, SelectionChangedEventArgs e)
    {
        TextEngineChanged?.Invoke(SelectedTextEngine);
        UpdateApiKeyWarnings();
    }

    private void OnCaptionModeChanged(object sender, RoutedEventArgs e)
        => CaptionModeChanged?.Invoke(CaptionMonitorToggle.IsChecked == true);

    private void OnVoiceSourceChecked(object sender, RoutedEventArgs e)
    {
        if (_suppressSourceEvent) return;
        bool auto = sender == RadioSourceAuto;
        if (auto == _autoDetect) return;
        if (!auto)
        {
            SetAutoDetect(false);
            AutoDetectChanged?.Invoke(false);
            return;
        }

        bool needsKey = string.IsNullOrEmpty(_geminiApiKey);
        if (new AutoDetectConsentModal(needsKey) { Owner = this }.ShowDialog() != true)
        {
            SetAutoDetect(false);  // 동의하지 않으면 원래 방식으로 되돌린다
            return;
        }
        SetAutoDetect(true);
        AutoDetectChanged?.Invoke(true);
        if (needsKey) NavigateToApiConfig(TranslationEngine.Gemini);
    }

    private void OnEnterGeminiKey(object sender, RoutedEventArgs e) => NavigateToApiConfig(TranslationEngine.Gemini);

    private void OnApiSettingsClick(object sender, RoutedEventArgs e) => NavigateToApiConfig();

    public void NavigateToApiConfig(TranslationEngine initialEngine = TranslationEngine.MyMemory)
    {
        var dialog = new ApiConfigModal(_deepLApiKey, _geminiApiKey, _langblyApiKey, _myMemoryEmail, initialEngine) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            if (_deepLApiKey != dialog.DeepLApiKey)
            {
                _deepLApiKey = dialog.DeepLApiKey;
                DeepLApiKeyChanged?.Invoke(_deepLApiKey);
            }
            if (_geminiApiKey != dialog.GeminiApiKey)
            {
                _geminiApiKey = dialog.GeminiApiKey;
                GeminiApiKeyChanged?.Invoke(_geminiApiKey);
            }
            if (_langblyApiKey != dialog.LangblyApiKey)
            {
                _langblyApiKey = dialog.LangblyApiKey;
                LangblyApiKeyChanged?.Invoke(_langblyApiKey);
            }
            if (_myMemoryEmail != dialog.MyMemoryEmail)
            {
                _myMemoryEmail = dialog.MyMemoryEmail;
                MyMemoryEmailChanged?.Invoke(_myMemoryEmail);
            }
            UpdateApiKeyWarnings();
        }
    }

    private void UpdateApiKeyWarnings()
    {
        if (TextApiKeyWarning is null || VoiceApiKeyWarning is null || VoiceGeminiNote is null) return;

        AutoKeyWarning.Visibility = _autoDetect && string.IsNullOrEmpty(_geminiApiKey)
            ? Visibility.Visible : Visibility.Collapsed;

        TextApiKeyWarning.Visibility = SelectedTextEngine switch
        {
            TranslationEngine.DeepL   when string.IsNullOrEmpty(_deepLApiKey)   => Visibility.Visible,
            TranslationEngine.Gemini  when string.IsNullOrEmpty(_geminiApiKey)  => Visibility.Visible,
            TranslationEngine.Langbly when string.IsNullOrEmpty(_langblyApiKey) => Visibility.Visible,
            _ => Visibility.Collapsed,
        };

        VoiceApiKeyWarning.Visibility = SelectedVoiceEngine switch
        {
            TranslationEngine.DeepL      when string.IsNullOrEmpty(_deepLApiKey)   => Visibility.Visible,
            TranslationEngine.Gemini     when string.IsNullOrEmpty(_geminiApiKey)  => Visibility.Visible,
            TranslationEngine.GeminiLive when string.IsNullOrEmpty(_geminiApiKey)  => Visibility.Visible,  // Gemini 키 공유
            TranslationEngine.Langbly    when string.IsNullOrEmpty(_langblyApiKey) => Visibility.Visible,
            _ => Visibility.Collapsed,
        };
        if (_autoDetect) VoiceApiKeyWarning.Visibility = Visibility.Collapsed;  // 고른 엔진을 쓰지 않는 동안

        // Gemini는 음성에 쓰면 한도 소진/지연 우려가 있어 엔진 선택과 무관하게(키 유무 상관없이) 안내
        VoiceGeminiNote.Visibility = !_autoDetect && SelectedVoiceEngine == TranslationEngine.Gemini
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnMonitorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressMonitorEvent) return;
        MonitorIndexChanged?.Invoke(MonitorCombo.SelectedIndex);
    }

    private void OnShowLangOverlayChanged(object sender, RoutedEventArgs e)
        => ShowLanguageOverlayChanged?.Invoke(ShowLangOverlayToggle.IsChecked == true);

    private void OnChatHideChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressChatHideEvent) return;
        if (int.TryParse((ChatHideCombo.SelectedItem as ComboBoxItem)?.Tag as string, out var seconds))
            ChatHideSecondsChanged?.Invoke(seconds);
    }

    private void OnOverlayEditRequested(object sender, RoutedEventArgs e)
        => OverlayPositionEditRequested?.Invoke();

    private void OnChangeCaptureHotkey(object sender, RoutedEventArgs e)
        => ChangeCaptureHotkeyRequested?.Invoke();

    private void OnChangeInputHotkey(object sender, RoutedEventArgs e)
        => ChangeInputHotkeyRequested?.Invoke();

    private void OnSetCaptureRegion(object sender, RoutedEventArgs e)
        => SetCaptureRegionRequested?.Invoke();

    private void OnCaptureRegionModeChanged(object sender, RoutedEventArgs e)
        => CaptureRegionModeChanged?.Invoke(RadioCaptureCustom.IsChecked == true);

    // 커스텀 X 버튼: 트레이로 숨김
    private void OnClose(object sender, RoutedEventArgs e) => Hide();

    // Alt+F4 등 OS 레벨 닫기: 앱 종료 중이 아니면 트레이로 숨김
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(ResizeHook);
    }

    private IntPtr ResizeHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != 0x0084) return IntPtr.Zero; // WM_NCHITTEST

        var pos = PointFromScreen(new System.Windows.Point(
            (short)(lParam.ToInt32() & 0xFFFF),
            (short)((lParam.ToInt32() >> 16) & 0xFFFF)));

        const int B = 8;
        double w = ActualWidth, h = ActualHeight;
        bool left = pos.X < B,  right = pos.X > w - B;
        bool top  = pos.Y < B,  bottom = pos.Y > h - B;

        if (top    && left)  { handled = true; return (IntPtr)13; } // HTTOPLEFT
        if (top    && right) { handled = true; return (IntPtr)14; } // HTTOPRIGHT
        if (bottom && left)  { handled = true; return (IntPtr)16; } // HTBOTTOMLEFT
        if (bottom && right) { handled = true; return (IntPtr)17; } // HTBOTTOMRIGHT
        if (left)            { handled = true; return (IntPtr)10; } // HTLEFT
        if (right)           { handled = true; return (IntPtr)11; } // HTRIGHT
        if (top)             { handled = true; return (IntPtr)12; } // HTTOP
        if (bottom)          { handled = true; return (IntPtr)15; } // HTBOTTOM

        return IntPtr.Zero;
    }

    private void OnHeaderDrag(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
            DragMove();
    }
}
