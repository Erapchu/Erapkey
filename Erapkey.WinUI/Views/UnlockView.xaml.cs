using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Erapkey.WinUI.Views;

public sealed partial class UnlockView : UserControl
{
    public UnlockView(UnlockViewModel viewModel, IntPtr ownerHandle)
    {
        ViewModel = viewModel;
        viewModel.OwnerHandle = ownerHandle;
        InitializeComponent();
        // Leaving is closing the window before the first unlock; afterwards the application stays in the tray.
        ExitButton.Visibility = App.Current.KeepsRunningInTray ? Visibility.Collapsed : Visibility.Visible;
        Loaded += (_, _) =>
        {
            ViewModel.RefreshCapsLock();
            FocusPassword();
        };
        Unloaded += (_, _) => ViewModel.Cancel();
    }

    public UnlockViewModel ViewModel { get; }

    public void FocusPassword() => PasswordInput.Focus(FocusState.Programmatic);

    public void ShowStartupError(string message)
    {
        StartupError.Title = Erapkey.Core.Helpers.Constants.AppName;
        StartupError.Message = message;
        StartupError.IsOpen = true;
        EnterButton.IsEnabled = false;
        WindowsHelloButton.IsEnabled = false;
    }

    /// <summary>Windows locked while the screen was showing: drop the typed password and any unlock in progress.</summary>
    public void ResetForSessionLock()
    {
        ViewModel.Cancel();
        PasswordInput.Password = "";
    }

    private void PasswordInput_PasswordChanged(object sender, RoutedEventArgs e)
    {
        var password = PasswordInput.Password;
        ViewModel.Password = password;
        if (ViewModel.IsCreatingVault)
            StrengthMeter.Schedule(() => PasswordInput.Password, password.Length != 0);
    }

    private void PasswordInput_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && ViewModel.UnlockCommand.CanExecute(null))
        {
            e.Handled = true;
            ViewModel.UnlockCommand.Execute(null);
        }
    }

    private void PasswordInput_KeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.CapitalLock)
            ViewModel.RefreshCapsLock();
    }

    private void PasswordInput_GotFocus(object sender, RoutedEventArgs e) => ViewModel.RefreshCapsLock();

    private void ExitButton_Click(object sender, RoutedEventArgs e) => App.Current.Quit();
}
