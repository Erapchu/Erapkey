using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Views;

public sealed partial class CloudSyncPage : Page
{
    public CloudSyncPage() => InitializeComponent();

    public SettingsViewModel ViewModel { get; } = App.Main.Settings;
}
