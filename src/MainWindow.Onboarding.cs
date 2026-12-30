using AlctClient.Core;
using AlctClient.Utils;
using AlctClient.Views.Windows;

namespace AlctClient;

public partial class MainWindow
{
    private void RunOnboardingIfNeeded()
    {
        if (_userSettings.OnboardingComplete) return;

        var onboarding = new OnboardingWindow(
            _userSettings.CaptureHotkeyModifiers, _userSettings.CaptureHotkeyVKey,
            _userSettings.InputHotkeyModifiers,   _userSettings.InputHotkeyVKey,
            _userSettings.SourceLang, _userSettings.EffectiveUserLang);

        onboarding.ApiKeysRegistered  += OnOnboardingApiKeysRegistered;
        onboarding.UiLanguageSelected += locale => OnOnboardingUiLanguageSelected(onboarding, locale);
        onboarding.SourceLangSelected += OnOnboardingSourceLangSelected;
        onboarding.AutoDetectAgreed += OnOnboardingAutoDetectAgreed;
        onboarding.OnboardingCompleted += OnOnboardingReachedDone;
        onboarding.SetApiKeys(
            _translation.GetCredential(TranslationEngine.DeepL), _translation.GetCredential(TranslationEngine.Gemini),
            _translation.GetCredential(TranslationEngine.Langbly), _translation.GetCredential(TranslationEngine.MyMemory));

        onboarding.ShowDialog();

        if (_userSettings.OnboardingComplete && _userSettings.ShowLanguageOverlay)
            _langOverlay.Show();
    }

    private void OnOnboardingReachedDone()
    {
        _userSettings.CompleteOnboarding();
        UserSettingsService.Save(_userSettings);
    }

    private void OnOnboardingUiLanguageSelected(OnboardingWindow onboarding, string locale)
    {
        _userSettings.ChooseUiLanguage(locale);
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

    // 온보딩에서 자동 감지에 동의하고 키까지 넣었다. 소리 전송은 온보딩 창을 닫은 뒤 RestoreCaptionsAsync에서 시작한다.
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
