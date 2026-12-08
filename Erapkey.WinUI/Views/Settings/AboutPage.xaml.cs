using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Views;

public sealed partial class AboutPage : Page
{
    public AboutPage() => InitializeComponent();

    public SettingsViewModel ViewModel { get; } = App.Main.Settings;
}
