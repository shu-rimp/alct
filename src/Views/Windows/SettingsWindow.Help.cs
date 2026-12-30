using AlctClient.Utils;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AlctClient.Views.Windows;

// 도움말 탭 — 사용법 영상 캐러셀과 처음 설정 다시 보기. 저절로 넘기지 않고, 탭이 보이는 동안 보고 있는 장만 재생한다.
public partial class SettingsWindow
{
    private sealed record GuideSlide(string TitleKey, string TextKey, string Video);

    private static readonly GuideSlide[] _guideSlides =
    {
        new("Common.TextTranslationIcon",  "Help.GuideText",  "chat-translation-demo.mp4"),
        new("Onboarding.InputTitle",       "Help.GuideInput", "input-translation-demo.mp4"),
        new("Common.VoiceTranslationLive", "Help.GuideVoice", "voice-translation-demo.mp4"),
        new("Help.GuidePackTitle",         "Help.GuidePack",  "livecaptions-install.mp4"),
    };

    private int _guideIndex;

    private void InitGuide()
    {
        for (int i = 0; i < _guideSlides.Length; i++)
        {
            int index = i;
            var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(5, 0, 5, 0), Cursor = System.Windows.Input.Cursors.Hand };
            dot.MouseLeftButtonDown += (_, e) => { e.Handled = true; GoToGuide(index); };  // 창 끌기로 넘어가지 않게
            GuideDots.Children.Add(dot);
        }
        ShowGuideTexts();
    }

    private void GoToGuide(int index)
    {
        _guideIndex = (index + _guideSlides.Length) % _guideSlides.Length;
        ShowGuideTexts();
        PlayGuide();
    }

    private void ShowGuideTexts()
    {
        var slide = _guideSlides[_guideIndex];
        GuideTitle.Text = L.T(slide.TitleKey);
        GuideText.Text = L.T(slide.TextKey);
        GuideHotkey.Text = _guideIndex switch { 0 => CaptureHotkeyLabel.Text, 1 => InputHotkeyLabel.Text, _ => "" };
        GuideHotkeyBadge.Visibility = GuideHotkey.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < GuideDots.Children.Count; i++)
            ((Ellipse)GuideDots.Children[i]).Fill = (SolidColorBrush)FindResource(i == _guideIndex ? "AccentBrush" : "TextMutedBrush");
    }

    private void PlayGuide()
    {
        GuideVideoError.Visibility = Visibility.Collapsed;
        GuideMedia.Source = AssetCache.ResolveMediaUri(_guideSlides[_guideIndex].Video);
        GuideMedia.Play();
    }

    // 다른 탭으로 가거나 창을 트레이로 숨길 때도 불린다
    private void OnHelpVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (PanelHelp.IsVisible) { PlayGuide(); return; }
        GuideMedia.Stop();
        GuideMedia.Source = null;
    }

    private void OnGuideMediaEnded(object sender, RoutedEventArgs e)
    {
        GuideMedia.Position = TimeSpan.Zero;
        GuideMedia.Play();
    }

    // 영상은 앱에 들어 있지 않고 인터넷에서 받아 온다
    private void OnGuideMediaFailed(object sender, ExceptionRoutedEventArgs e) => GuideVideoError.Visibility = Visibility.Visible;

    private void OnGuidePrev(object sender, RoutedEventArgs e) => GoToGuide(_guideIndex - 1);
    private void OnGuideNext(object sender, RoutedEventArgs e) => GoToGuide(_guideIndex + 1);

    private void OnReplayOnboarding(object sender, RoutedEventArgs e) => ReplayOnboardingRequested?.Invoke();
}
