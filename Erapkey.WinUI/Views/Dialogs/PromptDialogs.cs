using Erapkey.Core.Services;
using Erapkey.Core.Services.Browser;
using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Views.Dialogs;

/// <summary>
/// Questions from the pipe servers: may a browser connect, may a program use an SSH key.
/// Enter and Escape deny, so that a keystroke meant for another window cannot allow anything.
/// </summary>
public static class PromptDialogs
{
    private static readonly TimeSpan SshTimeout = TimeSpan.FromMinutes(1);

    public static async Task<bool> ConfirmBrowserPairingAsync(DialogService dialogs, BrowserPairingRequest request, CancellationToken cancellationToken)
    {
        var browser = request.Browser == "?" ? request.Name : $"{request.Name} ({request.Browser})";
        // 482 917: two groups are easier to compare.
        var code = request.Code.Length == 6 ? request.Code[..3] + " " + request.Code[3..] : request.Code;
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(Wrapped(L.Get("BrowserPairingHint")));
        content.Children.Add(Field(L.Get("BrowserPairingBrowser"), new TextBlock { Text = browser, IsTextSelectionEnabled = true }));
        content.Children.Add(Field(L.Get("BrowserPairingCode"), new TextBlock
        {
            Text = code,
            FontSize = 28,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            IsTextSelectionEnabled = true
        }));

        var dialog = new ContentDialog
        {
            Title = L.Get("BrowserPairingHeader"),
            Content = content,
            PrimaryButtonText = L.Get("BrowserPairingAllow"),
            CloseButtonText = L.Get("SshAgentDeny"),
            DefaultButton = ContentDialogButton.Close
        };
        return await dialogs.ShowAsync(dialog, cancellationToken) == ContentDialogResult.Primary;
    }

    public static async Task<(bool Allowed, bool Remember)> ConfirmSshRequestAsync(DialogService dialogs, string keyName, PipeClient client,
        CancellationToken cancellationToken)
    {
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(Field(L.Get("SshAgentConfirmKey"), new TextBlock { Text = keyName, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap }));
        var program = new StackPanel();
        program.Children.Add(new TextBlock { Text = client.DisplayName, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap });
        if (client.Chain.FirstOrDefault()?.Path is { Length: > 0 } path)
        {
            program.Children.Add(new TextBlock
            {
                Text = path,
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            });
        }
        content.Children.Add(Field(L.Get("SshAgentConfirmProgram"), program));
        var remember = new CheckBox { Content = L.Get("SshAgentRemember") };
        content.Children.Add(remember);

        var dialog = new ContentDialog
        {
            Title = L.Get("SshAgentConfirmHeader"),
            Content = content,
            PrimaryButtonText = L.Get("SshAgentAllow"),
            CloseButtonText = L.Get("SshAgentDeny"),
            DefaultButton = ContentDialogButton.Close
        };

        // Without an answer the request is denied after a minute.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SshTimeout);
        var allowed = await dialogs.ShowAsync(dialog, timeout.Token) == ContentDialogResult.Primary;
        return (allowed, allowed && remember.IsChecked == true);
    }

    private static TextBlock Wrapped(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static StackPanel Field(string label, UIElement value)
    {
        var field = new StackPanel { Spacing = 2 };
        field.Children.Add(new TextBlock
        {
            Text = label,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
        });
        field.Children.Add(value);
        return field;
    }
}
