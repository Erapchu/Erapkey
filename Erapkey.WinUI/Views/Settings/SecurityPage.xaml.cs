using CommunityToolkit.Mvvm.Messaging;
using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Views;

public sealed partial class SecurityPage : Page
{
    public SecurityPage() => InitializeComponent();

    public SettingsViewModel ViewModel { get; } = App.Main.Settings;

    public string PairedBrowsersMessage(int count) => count == 0 ? L.Get("NoPairedBrowsers") : "";

    private void CopyPipe_Click(object sender, RoutedEventArgs e) =>
        WeakReferenceMessenger.Default.Send(new CopyRequest(ViewModel.SshAgentPipePath));

    private void RemovePairing_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PairedBrowser browser)
            ViewModel.RemovePairingCommand.Execute(browser);
    }

    private void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BackupItem backup)
            ViewModel.RestoreBackupCommand.Execute(backup);
    }
}
