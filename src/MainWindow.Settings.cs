using AlctClient.Core;
using AlctClient.Utils;

namespace AlctClient;

public partial class MainWindow
{
    private TrayIconManager? _tray;
    private bool _updatingLang;
    private bool _updatingCaption;

    private void InitTray()
    {
        _tray = new TrayIconManager();
        _tray.OpenSettingsRequested += () => Dispatcher.Invoke(() =>
        {
            _settings.Show();
            _settings.Activate();
        });
        _tray.ExitRequested += () => Dispatcher.Invoke(ShutdownApp);
    }

    private void InitSettings()
    {
        _settings.SourceLangChanged += async lang =>
        {
            _langOverlay.SetLanguage(lang);
            if (_updatingLang) return;
            await HandleSourceLangChangedAsync(lang);
        };

        _settings.CaptionModeChanged += async enabled =>
        {
            _langOverlay.SetCaptionMode(enabled);
            if (_updatingCaption) return;
            await HandleCaptionModeChangedAsync(enabled);
        };

        _settings.AutoDetectChanged += async auto => await HandleAutoDetectChangedAsync(auto);

        _langOverlay.LanguageChanged += async lang =>
        {
            _updatingLang = true;
            Dispatcher.Invoke(() => _settings.SetSourceLang(lang));
            _updatingLang = false;
            await HandleSourceLangChangedAsync(lang, fromQuickOverlay: true);
        };

        // 번역 엔진에만 영향을 주므로 라이브 캡션은 건드리지 않는다
        _settings.UserLangChanged += lang =>
        {
            if (_updatingLang) return;
            _userSettings.UserLang = lang;
            UserSettingsService.Save(_userSettings);
            _lastInputTranslation = null;
        };

        _settings.UiLanguageChanged += locale =>
        {
            if (_updatingLang) return;
            _userSettings.UiLanguage = locale;
            UserSettingsService.Save(_userSettings);
            L.SetLocale(locale);
        };

        _langOverlay.CaptionModeChanged += async enabled =>
        {
            _updatingCaption = true;
            Dispatcher.Invoke(() => _settings.SetCaptionMode(enabled));
            _updatingCaption = false;
            await HandleCaptionModeChangedAsync(enabled, fromQuickOverlay: true);
        };

        _settings.ShowLanguageOverlayChanged += show =>
        {
            if (show) _langOverlay.Show();
            else _langOverlay.Hide();
            _userSettings.ShowLanguageOverlay = show;
            UserSettingsService.Save(_userSettings);
        };

        _settings.ChatHideSecondsChanged += seconds =>
        {
            _userSettings.ChatHideSeconds = seconds;
            _overlay.SetAutoHideSeconds(seconds);
            UserSettingsService.Save(_userSettings);
        };

        _settings.ChangeCaptureHotkeyRequested += RebindCaptureHotkey;
        _settings.ChangeInputHotkeyRequested   += RebindInputHotkey;

        _settings.ReplayOnboardingRequested += async () => await ReplayOnboardingAsync();

        _settings.OverlayPositionEditRequested += () => EnterEditMode();
        _settings.SetCaptureRegionRequested    += () => EnterCaptureRegionEditMode();

        _settings.CaptureRegionModeChanged += isCustom =>
        {
            if (!isCustom)
            {
                _userSettings.UseCustomCaptureRegion = false;
                _screenCapture.SetCaptureRegion(ScreenCaptureService.GetDefaultCaptureRegion(GetSelectedScreen()));
                UserSettingsService.Save(_userSettings);
            }
        };

        _settings.MonitorIndexChanged += index =>
        {
            var oldScreen = GetSelectedScreen();
            _userSettings.MonitorIndex = index;
            var newScreen = GetSelectedScreen();
            TranslateAllOverlaysToMonitor(oldScreen, newScreen);
            UpdateCaptureRegionForMonitor(oldScreen, newScreen);
            SaveOverlayPositions();
            UserSettingsService.Save(_userSettings);
        };

        _settings.DeepLApiKeyChanged += key =>
        {
            _translation.UpdateCredential(TranslationEngine.DeepL, key);
            SaveAppSetting("DeepLApiKey", key);
        };

        _settings.GeminiApiKeyChanged += async key =>
        {
            _translation.UpdateCredential(TranslationEngine.Gemini, key);
            SaveAppSetting("GeminiApiKey", key);
            if (_userSettings.AutoDetectVoice) await SyncCaptionsAsync();  // 새 키로 다시 연결하거나, 키를 지웠으면 멈춘다
        };

        _settings.LangblyApiKeyChanged += key =>
        {
            _translation.UpdateCredential(TranslationEngine.Langbly, key);
            SaveAppSetting("LangblyApiKey", key);
        };

        _settings.MyMemoryEmailChanged += email =>
        {
            _translation.UpdateCredential(TranslationEngine.MyMemory, email);
            SaveAppSetting("MyMemoryEmail", email);
        };

        _settings.VoiceEngineChanged += engine =>
        {
            if (!_userSettings.AutoDetectVoice) _translation.SetVoiceEngine(engine);
            SaveAppSetting("VoiceTranslationEngine", engine.ToString());
        };

        _settings.TextEngineChanged += engine =>
        {
            _translation.SetTextEngine(engine);
            SaveAppSetting("TextTranslationEngine", engine.ToString());
            _lastInputTranslation = null;  // 엔진이 바뀌면 같은 원문도 번역 결과가 달라지므로 직전 번역 비교값 초기화
        };
    }
}
