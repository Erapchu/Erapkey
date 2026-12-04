using Erapkey.Core.Localization;
using Erapkey.Core.Models;
using Erapkey.Core.Services.Passkeys;
using Erapkey.Desktop.Services.Passkeys;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace Erapkey.Desktop.Views.Windows;

public partial class PasskeyConfirmWindow : Window
{
    private readonly Func<nint, string, Task> _verify;
    private readonly string _user;
    private bool _closed;

    internal PasskeyMatch SelectedPasskey => (Choices.SelectedItem as Choice)?.Passkey;
    internal Guid? SelectedLogin => (Choices.SelectedItem as Choice)?.LoginId;
    internal Exception VerificationError { get; private set; }

    internal PasskeyConfirmWindow(nint owner, string rpId, string user, bool create, PasskeyMatch[] matches,
        Credential[] logins, Func<nint, string, Task> verify)
    {
        InitializeComponent();
        if (owner != 0)
        {
            new WindowInteropHelper(this).Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        _verify = verify;
        _user = user;
        var localization = LocalizationManager.Instance;
        Heading.Text = localization[create ? "PasskeyCreate" : "PasskeySignIn"];
        Site.Text = rpId;
        var items = create
            ? logins.Select(login => new Choice(login.NameField.Value, LoginId: login.Id))
                .Append(new Choice(localization["PasskeyNewLogin"])).ToArray()
            : matches.Select(match => new Choice(
                WindowsPasskeyApi.NonEmpty(match.Passkey.UserName, match.Credential.NameField.Value), match)).ToArray();
        Account.Text = create ? user : items[0].Name;
        Account.Visibility = create || items.Length == 1 ? Visibility.Visible : Visibility.Collapsed;
        Choices.ItemsSource = items;
        Choices.SelectedIndex = 0;
        Choices.Visibility = items.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        Closed += (_, _) => _closed = true;
    }

    private async void Confirm(object sender, RoutedEventArgs e)
    {
        ContinueButton.IsEnabled = false;
        Choices.IsEnabled = false;
        try
        {
            await _verify(new WindowInteropHelper(this).Handle, _user ?? SelectedPasskey?.Passkey.UserName ?? string.Empty);
            if (!_closed)
                DialogResult = true;
        }
        catch (Exception error)
        {
            if (!_closed)
            {
                VerificationError = error;
                DialogResult = false;
            }
        }
    }

    internal void Cancel()
    {
        if (!_closed)
            Close();
    }

    private sealed record Choice(string Name, PasskeyMatch Passkey = null, Guid? LoginId = null)
    {
        public override string ToString() => Name;
    }
}
