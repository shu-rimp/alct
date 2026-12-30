using AlctClient.Utils;
using System.Text.Json.Serialization;

namespace AlctClient.Core;

public class UserSettings
{
    // 상대 언어 — 음성·채팅을 읽을 언어이자 입력 번역의 도착 언어
    public string SourceLang { get; set; } = "ja-JP";

    // 내 언어 — 번역 결과의 언어이자 입력 번역의 출발 언어. null = 아직 고른 적 없음(온보딩 전) → UI 언어를 따른다
    public string? UserLang { get; set; }

    [JsonIgnore]
    public string EffectiveUserLang => UserLang ?? L.LangOf(EffectiveUiLanguage);

    // UI 언어("en" "ko" "ja" "zh"). null = 아직 고른 적 없음 → Windows 표시 언어를 따른다
    public string? UiLanguage { get; set; }

    [JsonIgnore]
    public string EffectiveUiLanguage => UiLanguage ?? L.FromWindows();

    // 언어를 고를 수 없던 버전에서 온 사용자는 늘 한국어 화면에서 한국어로 번역받았다 — 그대로 유지한다
    internal void Migrate()
    {
        if (OnboardingComplete)
        {
            UserLang ??= "ko-KR";
            UiLanguage ??= "ko";
        }
        else AvoidSameLanguage();
    }

    // 온보딩에서 UI 언어를 고르면 내 언어도 따라 바뀐다
    internal void ChooseUiLanguage(string locale)
    {
        UiLanguage = locale;
        AvoidSameLanguage();
    }

    // 온보딩을 마치면 언어를 확정해 저장한다. 비워 두면 다음 실행 때 Migrate가 예전 사용자로 보고 한국어로 바꾼다.
    internal void CompleteOnboarding()
    {
        UserLang ??= EffectiveUserLang;
        UiLanguage ??= EffectiveUiLanguage;
        OnboardingComplete = true;
    }

    // 상대 언어 기본값(일본어)이 새 사용자의 내 언어와 겹치면 번역할 것이 없으므로 다른 언어로 바꾼다
    private void AvoidSameLanguage()
    {
        if (SourceLang == EffectiveUserLang) SourceLang = EffectiveUserLang == "ja-JP" ? "en-US" : "ja-JP";
    }

    public bool CaptionModeEnabled { get; set; } = false;

    // 음성 언어 자동 감지. PC 소리를 구글로 보내므로 동의 창을 거쳐야만 켜진다
    public bool AutoDetectVoice { get; set; } = false;
    public double OverlayOpacity { get; set; } = 0.7;
    public double OverlayFontSize { get; set; } = 15;
    public bool ShowLanguageOverlay { get; set; } = true;
    public int ChatHideSeconds { get; set; } = 5;  // 채팅 번역 오버레이 자동 숨김(초). 0 = 무제한(ESC/다음 캡처로만 숨김)

    public double VoiceOverlayLeft  { get; set; } = -1;
    public double VoiceOverlayTop   { get; set; } = 30;
    public double VoiceOverlayWidth { get; set; } = 700;

    public double TextOverlayLeft   { get; set; } = -1;
    public double TextOverlayTop    { get; set; } = 80;
    public double TextOverlayWidth  { get; set; } = 280;

    public int MonitorIndex { get; set; } = 0;

    public bool UseCustomCaptureRegion { get; set; } = false;
    public int CustomCaptureX      { get; set; } = 0;
    public int CustomCaptureY      { get; set; } = 0;
    public int CustomCaptureWidth  { get; set; } = 0;
    public int CustomCaptureHeight { get; set; } = 0;

    public uint CaptureHotkeyModifiers { get; set; } = (uint)HotkeyModifiers.Ctrl;
    public uint CaptureHotkeyVKey      { get; set; } = 0x54; // T
    public uint InputHotkeyModifiers   { get; set; } = (uint)HotkeyModifiers.Ctrl;
    public uint InputHotkeyVKey        { get; set; } = 0x47; // G

    public bool OnboardingComplete { get; set; } = false;
}
