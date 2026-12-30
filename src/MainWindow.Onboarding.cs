using AlctClient.Core;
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
            _userSettings.SourceLang);

        onboarding.ApiKeysRegistered  += OnOnboardingApiKeysRegistered;
        onboarding.SourceLangSelected += OnOnboardingSourceLangSelected;
        onboarding.OnboardingCompleted += OnOnboardingReachedDone;

        onboarding.ShowDialog();

        if (_userSettings.OnboardingComplete && _userSettings.ShowLanguageOverlay)
            _langOverlay.Show();
    }

    private void OnOnboardingReachedDone()
    {
        _userSettings.OnboardingComplete = true;
        UserSettingsService.Save(_userSettings);
    }

    private void OnOnboardingSourceLangSelected(string lang)
    {
        _userSettings.SourceLang = lang;
        UserSettingsService.Save(_userSettings);
        // 화면만 맞춘다 — 변경 처리까지 하면 설치 안내용으로 띄운 라이브 캡션을 재시작해 숨겨버린다
        _updatingLang = true;
        _settings.SetSourceLang(lang);
        _updatingLang = false;
    }

    private void OnOnboardingApiKeysRegistered(string deepLKey, string geminiKey, string langblyKey, string myMemoryEmail)
    {
        if (!string.IsNullOrEmpty(deepLKey))
        {
            _translation.UpdateCredential(TranslationEngine.DeepL, deepLKey);
            SaveAppSetting("DeepLApiKey", deepLKey);
            _settings.SetDeepLApiKey(deepLKey);
        }
        if (!string.IsNullOrEmpty(geminiKey))
        {
            _translation.UpdateCredential(TranslationEngine.Gemini, geminiKey);
            SaveAppSetting("GeminiApiKey", geminiKey);
            _settings.SetGeminiApiKey(geminiKey);
        }
        if (!string.IsNullOrEmpty(langblyKey))
        {
            _translation.UpdateCredential(TranslationEngine.Langbly, langblyKey);
            SaveAppSetting("LangblyApiKey", langblyKey);
            _settings.SetLangblyApiKey(langblyKey);
        }
        if (!string.IsNullOrEmpty(myMemoryEmail))
        {
            _translation.UpdateCredential(TranslationEngine.MyMemory, myMemoryEmail);
            SaveAppSetting("MyMemoryEmail", myMemoryEmail);
            _settings.SetMyMemoryEmail(myMemoryEmail);
        }
    }
}
