using System.Text.Json.Serialization;

namespace AlctClient.Core;

public class UserSettings
{
    public const string DEFAULT_USER_LANG = "ko-KR";

    // 상대 언어 — 음성·채팅을 읽을 언어이자 입력 번역의 도착 언어
    public string SourceLang { get; set; } = "ja-JP";

    // 내 언어 — 번역 결과의 언어이자 입력 번역의 출발 언어. null = 아직 고른 적 없음
    public string? UserLang { get; set; }

    [JsonIgnore]
    public string EffectiveUserLang => UserLang ?? DEFAULT_USER_LANG;

    // 내 언어를 고를 수 없던 버전에서 온 사용자는 늘 한국어로 번역받았다 — 기본값이 바뀌어도 그대로 유지한다
    internal void Migrate()
    {
        if (OnboardingComplete) UserLang ??= DEFAULT_USER_LANG;
    }

    public bool CaptionModeEnabled { get; set; } = false;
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
