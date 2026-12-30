using System.Windows;

namespace AlctClient.Views.Modals;

// 언어 자동 감지는 PC 소리를 구글로 보내므로, 켜기 전에 반드시 이 내용에 동의를 받는다.
public partial class AutoDetectConsentModal : Window
{
    public AutoDetectConsentModal(bool needsKey)
    {
        InitializeComponent();
        KeyNextText.Visibility = needsKey ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnAgree(object sender, RoutedEventArgs e) => DialogResult = true;
}
