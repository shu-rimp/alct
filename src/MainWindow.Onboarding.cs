using AlctClient.Core;
using AlctClient.Utils;
using AlctClient.Views.Windows;

namespace AlctClient;

public partial class MainWindow
{
    private void RunOnboardingIfNeeded()
    {
        if (_userSettings.OnboardingComplete) return;

        ShowOnboarding(replay: false);

        if (_userSettings.OnboardingComplete && _userSettings.ShowLanguageOverlay)
            _langOverlay.Show();
    }

    // 도움말의 "처음 설정 다시 보기". 언어팩 단계가 라이브 캡션 창을 직접 띄우므로 그동안 자막은 멈춰 둔다.
    private async Task ReplayOnboardingAsync()
    {
        await _captions.ApplyAsync(CaptionTarget.Off);
        ShowOnboarding(replay: true);
        if (Application.Current is not { } app || app.Dispatcher.HasShutdownStarted) return;

        // 도중에 상대 언어를 언어팩이 없는 언어로 바꿨을 수도 있으므로 언어를 바꿨을 때와 똑같이 처리한다
        if (_userSettings.AutoDetectVoice) await SyncCaptionsAsync();
        else await HandleSourceLangChangedAsync(_userSettings.SourceLang);
    }

    private void ShowOnboarding(bool replay)
    {
        var onboarding = new OnboardingWindow(
            _userSettings.CaptureHotkeyModifiers, _userSettings.CaptureHotkeyVKey,
            _userSettings.InputHotkeyModifiers,   _userSettings.InputHotkeyVKey,
            _userSettings.SourceLang, _userSettings.EffectiveUserLang, replay);
        if (replay) onboarding.Owner = _settings;
        onboarding.SetAutoDetect(_userSettings is { AutoDetectVoice: true, CaptionModeEnabled: true });

        onboarding.ApiKeysRegistered  += OnOnboardingApiKeysRegistered;
        onboarding.UiLanguageSelected += locale => OnOnboardingUiLanguageSelected(onboarding, locale);
        onboarding.SourceLangSelected += OnOnboardingSourceLangSelected;
        onboarding.AutoDetectAgreed += OnOnboardingAutoDetectAgreed;
        onboarding.ManualVoiceSelected += OnOnboardingManualVoiceSelected;
        onboarding.OnboardingCompleted += OnOnboardingReachedDone;
        onboarding.SetApiKeys(
            _translation.GetCredential(TranslationEngine.DeepL), _translation.GetCredential(TranslationEngine.Gemini),
            _translation.GetCredential(TranslationEngine.Langbly), _translation.GetCredential(TranslationEngine.MyMemory));

        onboarding.ShowDialog();
    }

    private void OnOnboardingReachedDone()
    {
        _userSettings.CompleteOnboarding();
        UserSettingsService.Save(_userSettings);
    }

    private void OnOnboardingUiLanguageSelected(OnboardingWindow onboarding, string locale)
    {
        if (_userSettings.OnboardingComplete) _userSettings.UiLanguage = locale;  // 다시 보는 중 — 이미 고른 번역 언어는 건드리지 않는다
        else _userSettings.ChooseUiLanguage(locale);
        UserSettingsService.Save(_userSettings);
        L.SetLocale(locale);
        SyncSettingsLanguages();
        onboarding.SetLanguages(_userSettings.SourceLang, _userSettings.EffectiveUserLang);
    }

    private void OnOnboardingSourceLangSelected(string lang)
    {
        _userSettings.SourceLang = lang;
        UserSettingsService.Save(_userSettings);
        SyncSettingsLanguages();
    }

    // 설정 창의 화면만 맞춘다 — 변경 처리까지 하면 설치 안내용으로 띄운 라이브 캡션을 재시작해 숨겨버린다
    private void SyncSettingsLanguages()
    {
        _updatingLang = true;
        _settings.SetSourceLang(_userSettings.SourceLang);
        _settings.SetUserLang(_userSettings.EffectiveUserLang);
        _settings.SetUiLanguage(_userSettings.EffectiveUiLanguage);
        _updatingLang = false;
    }

    // 온보딩에서 자동 감지에 동의하고 키까지 넣었다. 소리 전송은 온보딩 창을 닫은 뒤에 시작한다.
    private void OnOnboardingAutoDetectAgreed()
    {
        _userSettings.AutoDetectVoice = true;
        _userSettings.CaptionModeEnabled = true;
        UserSettingsService.Save(_userSettings);
        _translation.SetVoiceEngine(ActiveVoiceEngine(_settings.SelectedVoiceEngine));

        _updatingCaption = true;
        _settings.SetAutoDetect(true);
        _settings.SetCaptionMode(true);
        _langOverlay.SetCaptionMode(true);
        _updatingCaption = false;
    }

    private void OnOnboardingManualVoiceSelected()
    {
        _userSettings.AutoDetectVoice = false;
        UserSettingsService.Save(_userSettings);
        _translation.SetVoiceEngine(ActiveVoiceEngine(_settings.SelectedVoiceEngine));
        _settings.SetAutoDetect(false);
    }

    // 저장된 키를 채워서 연 창의 결과라 빈 값은 사용자가 지운 것이다
    private void OnOnboardingApiKeysRegistered(string deepLKey, string geminiKey, string langblyKey, string myMemoryEmail)
    {
        _translation.UpdateCredential(TranslationEngine.DeepL, deepLKey);
        SaveAppSetting("DeepLApiKey", deepLKey);
        _settings.SetDeepLApiKey(deepLKey);

        _translation.UpdateCredential(TranslationEngine.Gemini, geminiKey);
        SaveAppSetting("GeminiApiKey", geminiKey);
        _settings.SetGeminiApiKey(geminiKey);

        _translation.UpdateCredential(TranslationEngine.Langbly, langblyKey);
        SaveAppSetting("LangblyApiKey", langblyKey);
        _settings.SetLangblyApiKey(langblyKey);

        _translation.UpdateCredential(TranslationEngine.MyMemory, myMemoryEmail);
        SaveAppSetting("MyMemoryEmail", myMemoryEmail);
        _settings.SetMyMemoryEmail(myMemoryEmail);
    }
}
