using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Views;

public sealed partial class CloudSyncPage : Page
{
    public CloudSyncPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.LoadCloudsAsync();
    }

    public SettingsViewModel ViewModel { get; } = App.Main.Settings;
}
