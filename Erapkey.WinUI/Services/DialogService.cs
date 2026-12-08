using Erapkey.WinUI.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Services;

/// <summary>
/// Shows ContentDialogs in the main window, one at a time: WinUI allows a single open dialog, so the others wait their turn.
/// The window comes forward (from the tray too) before a dialog opens. Locking the vault closes them all.
/// </summary>
public sealed class DialogService
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly FrameworkElement _root;
    private readonly Action _bringToFront;
    private CancellationTokenSource _session = new();

    public DialogService(FrameworkElement root, Action bringToFront)
    {
        _root = root;
        _bringToFront = bringToFront;
    }

    /// <summary>Whether a dialog is open or waiting.</summary>
    public bool IsBusy => _turn.CurrentCount == 0;

    /// <summary>Shows the dialog once those before it closed; <see cref="ContentDialogResult.None"/> when cancelled or closed by a lock.</summary>
    public async Task<ContentDialogResult> ShowAsync(ContentDialog dialog, CancellationToken cancellationToken = default)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _session.Token);
        try
        {
            await _turn.WaitAsync(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return ContentDialogResult.None;
        }

        try
        {
            if (cancellation.IsCancellationRequested || _root.XamlRoot is null)
                return ContentDialogResult.None;

            _bringToFront();
            dialog.XamlRoot = _root.XamlRoot;
            // A dialog opens in the popup layer and does not inherit the theme chosen in settings.
            dialog.RequestedTheme = _root.ActualTheme;
            dialog.Style ??= (Style)Application.Current.Resources["DefaultContentDialogStyle"];
            // Cancellation can come from a worker thread. Close the dialog on the UI context.
            var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = cancellation.Token.Register(() => cancelled.TrySetResult());
            var showing = dialog.ShowAsync().AsTask();
            await Task.WhenAny(showing, cancelled.Task);
            if (!showing.IsCompleted)
                dialog.Hide();
            return await showing;
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Closes the open dialog and drops the waiting ones, e.g. when the vault locks.</summary>
    public void CloseAll()
    {
        var session = _session;
        _session = new CancellationTokenSource();
        session.Cancel();
    }

    public async Task<bool> ConfirmAsync(string title, string message, string primaryButton, CancellationToken cancellationToken = default)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = Text(message),
            PrimaryButtonText = primaryButton,
            CloseButtonText = L.Get("Cancel"),
            DefaultButton = ContentDialogButton.Close
        };
        return await ShowAsync(dialog, cancellationToken) == ContentDialogResult.Primary;
    }

    /// <summary>A Yes/No question; Yes is the default.</summary>
    public async Task<bool> AskAsync(string title, string message, CancellationToken cancellationToken = default)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = Text(message),
            PrimaryButtonText = L.Get("Yes"),
            CloseButtonText = L.Get("No"),
            DefaultButton = ContentDialogButton.Primary
        };
        return await ShowAsync(dialog, cancellationToken) == ContentDialogResult.Primary;
    }

    public Task MessageAsync(string title, string message, CancellationToken cancellationToken = default) =>
        ShowAsync(new ContentDialog
        {
            Title = title,
            Content = Text(message),
            CloseButtonText = L.Get("OK"),
            DefaultButton = ContentDialogButton.Close
        }, cancellationToken);

    private static TextBlock Text(string message) =>
        new() { Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
}
