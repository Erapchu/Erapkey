using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Views;

public sealed partial class SecurityPage : Page
{
    public SecurityPage()
    {
        InitializeComponent();
        // Pairings and backups change outside this page; they are read each time it opens.
        Loaded += (_, _) =>
        {
            ViewModel.LoadBrowserPairings();
            ViewModel.LoadBackups();
        };
    }

    public SettingsViewModel ViewModel { get; } = App.Main.Settings;

    public string PairedBrowsersMessage(int count) => count == 0 ? L.Get("NoPairedBrowsers") : "";

    private void RemovePairing_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PairedBrowser browser)
            ViewModel.RemovePairingCommand.Execute(browser);
    }

    private void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BackupItem backup && ViewModel.RestoreBackupCommand.CanExecute(backup))
            ViewModel.RestoreBackupCommand.Execute(backup);
    }
}
