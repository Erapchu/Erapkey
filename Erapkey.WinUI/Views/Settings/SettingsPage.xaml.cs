using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace Erapkey.WinUI.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsPage() => InitializeComponent();

    public SettingsViewModel ViewModel { get; } = App.Main.Settings;

    private void Open(Type page) =>
        Frame.Navigate(page, null, new SlideNavigationTransitionInfo { Effect = SlideNavigationTransitionEffect.FromRight });

    private void Appearance_Click(object sender, RoutedEventArgs e) => Open(typeof(AppearancePage));
    private void Security_Click(object sender, RoutedEventArgs e) => Open(typeof(SecurityPage));
    private void CloudSync_Click(object sender, RoutedEventArgs e) => Open(typeof(CloudSyncPage));
    private void About_Click(object sender, RoutedEventArgs e) => Open(typeof(AboutPage));
}
