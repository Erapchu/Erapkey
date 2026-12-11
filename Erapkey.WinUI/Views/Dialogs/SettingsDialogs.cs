using Erapkey.Core.Services;
using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Views.Dialogs;

/// <summary>
/// The dialogs of the settings pages, built in code as ContentDialogs: changing the master password, the password of
/// a vault file, and an operation in progress.
/// </summary>
public static class SettingsDialogs
{
    /// <summary>Changes the master password; true once the new one is applied.</summary>
    public static async Task<bool> ChangePasswordAsync(DialogService dialogs, CredentialsCryptoService vault)
    {
        var current = new PasswordBox { Header = L.Get("CurrentPassword"), MaxLength = 1000 };
        var next = new PasswordBox { Header = L.Get("NewPassword"), MaxLength = 1000 };
        var meter = new PasswordStrengthMeter();
        var error = new TextBlock
        {
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };
        var dialog = new ContentDialog
        {
            Title = L.Get("ChangePassword"),
            Content = new StackPanel { Spacing = 12, MinWidth = 320, Children = { current, next, meter, error } },
            PrimaryButtonText = L.Get("Save"),
            CloseButtonText = L.Get("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false
        };

        void Changed()
        {
            error.Visibility = Visibility.Collapsed;
            dialog.IsPrimaryButtonEnabled = current.Password.Length > 0 && next.Password.Length > 0;
        }
        current.PasswordChanged += (_, _) => Changed();
        next.PasswordChanged += (_, _) =>
        {
            meter.Schedule(() => next.Password, next.Password.Length != 0);
            Changed();
        };
        void ShowError(string key)
        {
            error.Text = L.Get(key);
            error.Visibility = Visibility.Visible;
        }

        var changed = false;
        var saving = false;
        dialog.Closing += (_, args) =>
        {
            // The dialog stays while the new password is being applied.
            if (saving)
                args.Cancel = true;
        };
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            args.Cancel = true;
            var newPassword = next.Password;
            if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 8)
            {
                ShowError("Minimum8Characters");
                return;
            }

            saving = true;
            current.IsEnabled = next.IsEnabled = dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = false;
            PasswordChangeResult result;
            try
            {
                result = await vault.ChangePasswordAsync(current.Password, newPassword);
            }
            finally
            {
                saving = false;
                current.IsEnabled = next.IsEnabled = dialog.IsPrimaryButtonEnabled = true;
            }

            switch (result)
            {
                case PasswordChangeResult.Changed:
                    changed = true;
                    dialog.Hide();
                    break;
                case PasswordChangeResult.IncorrectCurrentPassword:
                    current.Focus(FocusState.Programmatic);
                    current.SelectAll();
                    ShowError("CurrentPasswordIsIncorrect");
                    break;
                default:
                    ShowError("PasswordChangeFailed");
                    break;
            }
        };
        dialog.Opened += (_, _) => current.Focus(FocusState.Programmatic);

        await dialogs.ShowAsync(dialog);
        return changed;
    }

    /// <summary>Asks for the password of a vault file (a cloud copy or an old backup); null when cancelled.</summary>
    public static async Task<string?> AskFilePasswordAsync(DialogService dialogs)
    {
        var input = new PasswordBox { Header = L.Get("Password"), MinWidth = 320 };
        var dialog = new ContentDialog
        {
            Title = L.Get("InputPasswordOfFile"),
            Content = input,
            PrimaryButtonText = L.Get("OK"),
            CloseButtonText = L.Get("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false
        };
        input.PasswordChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(input.Password);
        dialog.Opened += (_, _) => input.Focus(FocusState.Programmatic);
        return await dialogs.ShowAsync(dialog) == ContentDialogResult.Primary ? input.Password : null;
    }

    /// <summary>
    /// Runs <paramref name="operation"/> while a progress dialog shows. Cancelling the dialog cancels the
    /// operation's token; the dialog closes when the operation ends.
    /// </summary>
    /// <exception cref="OperationCanceledException">The user cancelled and the operation observed it.</exception>
    public static async Task RunAsync(DialogService dialogs, string title, string message, Func<CancellationToken, Task> operation)
    {
        using var cancellation = new CancellationTokenSource();
        // Ends the dialog when the operation ends, also if the dialog is still waiting for its turn.
        using var finished = new CancellationTokenSource();
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new StackPanel
            {
                Spacing = 16,
                MinWidth = 320,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    new ProgressBar { IsIndeterminate = true }
                }
            },
            CloseButtonText = L.Get("Cancel"),
            DefaultButton = ContentDialogButton.Close
        };

        var shown = dialogs.ShowAsync(dialog, finished.Token);
        var running = RunOperationAsync();

        async Task RunOperationAsync()
        {
            try
            {
                await operation(cancellation.Token);
            }
            finally
            {
                finished.Cancel();
            }
        }

        await shown;
        if (!running.IsCompleted)
            cancellation.Cancel();
        await running;
    }
}
