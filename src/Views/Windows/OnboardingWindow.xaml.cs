using AlctClient.Core;
using AlctClient.Utils;
using AlctClient.Views.Modals;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace AlctClient.Views.Windows;

public partial class OnboardingWindow : Window
{
    private const int STEP_WELCOME     = 0;
    private const int STEP_CHAT        = 1;
    private const int STEP_INPUT       = 2;
    private const int STEP_VOICE       = 3;
    private const int STEP_VOICE_SETUP = 4;
    private const int STEP_DONE        = 5;

    // dot index per step (VOICE_SETUP shares dot with VOICE)
    private static readonly int[] DotMap = { 0, 1, 2, 3, 3, 4 };

    private FrameworkElement[]? _panels;
    private Ellipse[]? _dots;

    private readonly bool _voiceSupported;
    private readonly bool _installOnly;
    private readonly bool _replay;       // 도움말에서 다시 열었다 — 도중에 닫아도 앱은 계속 켜져 있다
    private bool _autoDetectOn;          // 이미 자동 감지를 쓰고 있으면 동의를 다시 묻지 않는다
    private readonly uint _captureMods;
    private readonly uint _captureVKey;
    private readonly uint _inputMods;
    private readonly uint _inputVKey;

    private string _sourceLang;
    private bool _packInstalled;

    private string _deepLKey = "", _geminiKey = "", _langblyKey = "", _myMemoryEmail = "";

    private DispatcherTimer? _pollTimer;

    public event Action<string, string, string, string>? ApiKeysRegistered;
    public event Action<string>? UiLanguageSelected;
    public event Action<string>? SourceLangSelected;
    public event Action? AutoDetectAgreed;
    public event Action? ManualVoiceSelected;
    public event Action? OnboardingCompleted;

    public OnboardingWindow(uint captureMods, uint captureVKey, uint inputMods, uint inputVKey, string sourceLang, string userLang, bool replay = false)
    {
        _replay = replay;
        _voiceSupported = WindowsApiHelper.IsLiveCaptionSupported();
        _installOnly    = false;
        InitializeComponent();
        _captureMods = captureMods;
        _captureVKey = captureVKey;
        _inputMods   = inputMods;
        _inputVKey   = inputVKey;
        _sourceLang  = sourceLang;
        SetLanguages(sourceLang, userLang);
        foreach (var button in UiLangPanel.Children.OfType<WpfRadioButton>())
            button.IsChecked = button.Tag as string == L.Locale;
        if (!_voiceSupported)  // Windows 10 — 자동 감지만 쓸 수 있다
        {
            VoiceSourceManual.IsEnabled = false;
            VoiceSourceManual.Opacity = 0.5;
            VoiceSourceAuto.IsChecked = true;
        }
        if (_replay) CloseBtn.ToolTip = null;
        Loaded += OnWindowLoaded;
    }

    private OnboardingWindow(string sourceLang)
    {
        _voiceSupported = true;
        _installOnly    = true;
        InitializeComponent();
        Title = L.T("Onboarding.PackTitle");
        _sourceLang = sourceLang;
        PackLangPanel.Visibility = Visibility.Collapsed;
        PackGuide.Text = L.T("Onboarding.PackInstall");
        Loaded += OnWindowLoaded;
    }

    public static OnboardingWindow ForLanguagePackInstall(string sourceLang) => new(sourceLang);

    public void SetAutoDetect(bool on)
    {
        _autoDetectOn = on;
        if (on) VoiceSourceAuto.IsChecked = true;
    }

    // 이미 저장된 키 — 키 입력 창에 그대로 보여주고, 있으면 다시 묻지 않는다
    public void SetApiKeys(string deepLKey, string geminiKey, string langblyKey, string myMemoryEmail)
    {
        _deepLKey = deepLKey;
        _geminiKey = geminiKey;
        _langblyKey = langblyKey;
        _myMemoryEmail = myMemoryEmail;
    }

    // 상대 언어 후보에서 내 언어는 뺀다
    public void SetLanguages(string sourceLang, string userLang)
    {
        _sourceLang = sourceLang;
        foreach (var button in new[] { PackJa, PackZh, PackEn, PackKo })
        {
            var lang = button.Tag as string;
            button.IsChecked = lang == sourceLang;
            button.Visibility = lang == userLang ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void OnUiLangChecked(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && (sender as FrameworkElement)?.Tag is string locale && locale != L.Locale)
            UiLanguageSelected?.Invoke(locale);
    }

    private async Task LoadLogoAsync()
    {
        var image = await AssetCache.GetImageAsync("alct.png");
        if (image is not null) LogoImage.Source = image;
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        _ = LoadLogoAsync();
        _panels = new FrameworkElement[]
        {
            Step0Panel, StepChatPanel, StepInputPanel,
            StepVoicePanel, StepVoiceSetupPanel, StepDonePanel
        };
        _dots = new Ellipse[] { Dot0, Dot1, Dot2, Dot3, Dot4 };

        if (_installOnly)
        {
            DotsPanel.Visibility = Visibility.Collapsed;
            GoToStep(STEP_VOICE_SETUP);
            return;
        }

        ChatHotkeyLabel.Text  = HotkeyManager.FormatHotkey(_captureMods, _captureVKey);
        InputHotkeyLabel.Text = HotkeyManager.FormatHotkey(_inputMods, _inputVKey);

        LoadDemoVideo(ChatDemoMedia,  "chat-translation-demo.mp4");
        LoadDemoVideo(InputDemoMedia, "input-translation-demo.mp4");
        LoadDemoVideo(VoiceDemoMedia, "voice-translation-demo.mp4");
        _ = LoadQualityImageAsync();
    }

    private void GoToStep(int step)
    {
        if (_panels == null) return;

        // install-only: STEP_DONE means "all done, close"
        if (_installOnly && step == STEP_DONE)
        {
            DialogResult = true;
            Close();
            return;
        }

        int leaving = GetCurrentStep();

        if (leaving == STEP_CHAT)        ChatDemoMedia.Stop();
        if (leaving == STEP_INPUT)       InputDemoMedia.Stop();
        if (leaving == STEP_VOICE)       VoiceDemoMedia.Stop();
        if (leaving == STEP_VOICE_SETUP) StopVoiceSetup();

        foreach (var p in _panels) p.Visibility = Visibility.Collapsed;
        _panels[step].Visibility = Visibility.Visible;
        UpdateDots(step);

        if (step == STEP_CHAT)        ChatDemoMedia.Play();
        if (step == STEP_INPUT)       InputDemoMedia.Play();
        if (step == STEP_VOICE)       VoiceDemoMedia.Play();
        if (step == STEP_VOICE_SETUP) StartVoiceSetup();
        if (step == STEP_DONE)        OnboardingCompleted?.Invoke();
    }

    private int GetCurrentStep()
    {
        if (_panels == null) return STEP_WELCOME;
        for (int i = 0; i < _panels.Length; i++)
            if (_panels[i].Visibility == Visibility.Visible) return i;
        return STEP_WELCOME;
    }

    private void UpdateDots(int step)
    {
        if (_dots == null || _installOnly) return;
        var active   = (SolidColorBrush)FindResource("AccentBrush");
        var inactive = (SolidColorBrush)FindResource("TextMutedBrush");
        int activeDot = DotMap[step];
        for (int i = 0; i < _dots.Length; i++)
            _dots[i].Fill = i == activeDot ? active : inactive;
    }

    // ── Step 0: Welcome ──

    private void OnStep0Start(object sender, RoutedEventArgs e) => GoToStep(STEP_CHAT);

    // ── Step 1: Chat ──

    private void OnChatBack(object sender, RoutedEventArgs e) => GoToStep(STEP_WELCOME);
    private void OnChatNext(object sender, RoutedEventArgs e) => GoToStep(STEP_INPUT);

    private void OnChatMediaEnded(object sender, RoutedEventArgs e)
    {
        ChatDemoMedia.Position = TimeSpan.Zero;
        ChatDemoMedia.Play();
    }

    // ── Step 2: Input ──

    private void OnInputBack(object sender, RoutedEventArgs e) => GoToStep(STEP_CHAT);

    private void OnInputNext(object sender, RoutedEventArgs e) => GoToStep(STEP_VOICE);

    private void OnInputMediaEnded(object sender, RoutedEventArgs e)
    {
        InputDemoMedia.Position = TimeSpan.Zero;
        InputDemoMedia.Play();
    }

    // ── Step 3: Voice intro ──

    private void OnVoiceBack(object sender, RoutedEventArgs e) => GoToStep(STEP_INPUT);
    private void OnVoiceSkip(object sender, RoutedEventArgs e) => GoToStep(STEP_DONE);

    private void OnVoiceNext(object sender, RoutedEventArgs e)
    {
        if (VoiceSourceAuto.IsChecked != true) { GoToStep(STEP_VOICE_SETUP); return; }

        // 자동 감지는 PC 소리를 구글로 보내므로 동의와 키가 모두 있어야 켜진다. 하나라도 없으면 이 화면에 남는다.
        bool needsKey = string.IsNullOrWhiteSpace(_geminiKey);
        if (!_autoDetectOn && new AutoDetectConsentModal(needsKey) { Owner = this }.ShowDialog() != true) return;
        if (needsKey) ShowApiConfig(TranslationEngine.Gemini);
        bool hasKey = !string.IsNullOrWhiteSpace(_geminiKey);
        VoiceKeyWarning.Visibility = hasKey ? Visibility.Collapsed : Visibility.Visible;
        if (!hasKey) return;

        if (!_autoDetectOn) AutoDetectAgreed?.Invoke();
        GoToStep(STEP_DONE);
    }

    private void OnVoiceMediaEnded(object sender, RoutedEventArgs e)
    {
        VoiceDemoMedia.Position = TimeSpan.Zero;
        VoiceDemoMedia.Play();
    }

    // ── Step 3b: Voice setup ──

    private void StartVoiceSetup()
    {
        ResetVoiceSetupStatus();
        StartInstallGuideVideo();
        LaunchLiveCaptions();

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _pollTimer.Tick += async (_, _) => await PollInstallStatusAsync();
        _pollTimer.Start();

        _ = PollInstallStatusAsync();
    }

    private void StopVoiceSetup()
    {
        _pollTimer?.Stop();
        _pollTimer = null;
        StopInstallGuideVideo();
    }

    private void ResetVoiceSetupStatus()
    {
        _packInstalled = false;
        PackName.Text = L.T("Pack." + LanguagePackService.RequiredPack(_sourceLang));
        EnglishPackNote.Visibility = _sourceLang == "en-US" ? Visibility.Visible : Visibility.Collapsed;
        UpdateInstallStatusUI(false, L.T("Onboarding.PackChecking"));
    }

    // 고른 언어의 팩 하나만 확인한다 — 다른 언어를 쓰게 되면 그때 설치를 안내한다
    private async Task PollInstallStatusAsync()
    {
        var lang = _sourceLang;
        bool installed = await LanguagePackService.IsInstalledAsync(lang);
        if (lang != _sourceLang) return;  // 확인하는 사이 언어를 바꿨다

        if (installed != _packInstalled)
            Logger.Info("Preflight", $"Language pack status changed — lang={lang}, installed={installed}");
        _packInstalled = installed;

        UpdateInstallStatusUI(installed, L.T(installed ? "Onboarding.PackInstalled" : "Onboarding.PackWaiting"));
    }

    private void UpdateInstallStatusUI(bool installed, string status)
    {
        var brush = (SolidColorBrush)FindResource(installed ? "TextSuccessBrush" : "TextMutedBrush");
        PackIcon.Text = installed ? "✓" : "○";
        PackIcon.Foreground = brush;
        PackStatus.Text = status;
        PackStatus.Foreground = brush;
        VoiceSetupNextBtn.IsEnabled = installed;
    }

    private void OnPackLangChecked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || (sender as FrameworkElement)?.Tag is not string lang || lang == _sourceLang) return;
        _sourceLang = lang;
        SourceLangSelected?.Invoke(lang);
        ResetVoiceSetupStatus();
        _ = PollInstallStatusAsync();
    }

    private void OnOpenLiveCaptions(object sender, RoutedEventArgs e) => LaunchLiveCaptions();

    private void OnVoiceSetupBack(object sender, RoutedEventArgs e)
    {
        if (_installOnly) { DialogResult = false; Close(); return; }
        GoToStep(STEP_VOICE);
    }

    private void OnVoiceSetupNext(object sender, RoutedEventArgs e)
    {
        if (!_installOnly) ManualVoiceSelected?.Invoke();
        GoToStep(STEP_DONE);
    }

    // ── Step 4: Done ──

    private void OnApiUpsellRegister(object sender, RoutedEventArgs e) => ShowApiConfig(TranslationEngine.MyMemory);

    private void ShowApiConfig(TranslationEngine initialEngine)
    {
        var modal = new ApiConfigModal(_deepLKey, _geminiKey, _langblyKey, _myMemoryEmail, initialEngine) { Owner = this };
        if (modal.ShowDialog() != true) return;
        SetApiKeys(modal.DeepLApiKey, modal.GeminiApiKey, modal.LangblyApiKey, modal.MyMemoryEmail);
        ApiKeysRegistered?.Invoke(_deepLKey, _geminiKey, _langblyKey, _myMemoryEmail);
    }

    private void OnComplete(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    // ── Video helpers ──

    private static void LoadDemoVideo(MediaElement media, string filename)
    {
        media.Source = AssetCache.ResolveMediaUri(filename);
    }

    private void StartInstallGuideVideo()
    {
        InstallGuideMedia.Source = AssetCache.ResolveMediaUri("livecaptions-install.mp4");
        InstallGuideMedia.Play();
    }

    private void OnGuideMediaEnded(object sender, RoutedEventArgs e)
    {
        InstallGuideMedia.Position = TimeSpan.Zero;
        InstallGuideMedia.Play();
    }

    private void StopInstallGuideVideo()
    {
        InstallGuideMedia.Stop();
        InstallGuideMedia.Source = null;
    }

    private async Task LoadQualityImageAsync()
    {
        var image = await AssetCache.GetImageAsync("translation-quality-compare.png");
        if (image is not null) QualityCompareImage.Source = image;
    }

    private static void LaunchLiveCaptions()
    {
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(@"C:\Windows\System32\LiveCaptions.exe")
                { UseShellExecute = true });
        }
        catch { }
    }

    // ── Window lifecycle ──

    private void OnWindowDrag(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed)
            DragMove();
    }

    private void OnCloseApp(object sender, RoutedEventArgs e)
    {
        if (_installOnly || _replay) { DialogResult = false; Close(); }
        else Application.Current.Shutdown();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_installOnly && !_replay && DialogResult != true)
            Application.Current.Shutdown();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _pollTimer?.Stop();
        ChatDemoMedia.Stop();
        InputDemoMedia.Stop();
        VoiceDemoMedia.Stop();
        StopInstallGuideVideo();
        base.OnClosed(e);
    }
}
