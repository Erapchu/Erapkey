using CommunityToolkit.Mvvm.Input;
using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace Erapkey.WinUI.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsPage() => InitializeComponent();

    public SettingsViewModel ViewModel { get; } = App.Main.Settings;

    /// <summary>Opens a settings page by its name: Appearance, Security, CloudSync or About.</summary>
    [RelayCommand]
    private void Open(string page)
    {
        var type = page switch
        {
            "Appearance" => typeof(AppearancePage),
            "Security" => typeof(SecurityPage),
            "CloudSync" => typeof(CloudSyncPage),
            _ => typeof(AboutPage)
        };
        Frame.Navigate(type, null, Ui.Transition(new SlideNavigationTransitionInfo { Effect = SlideNavigationTransitionEffect.FromRight }));
    }
}
