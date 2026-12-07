#if HEADLESS_SMOKE
using AsyncKeyedLock;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Styling;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erapkey.AvaloniaClient;

public partial class ShellWindow
{
    internal async Task RunSmokeAsync(DirectoryInfo scratch, IClassicDesktopStyleApplicationLifetime desktop, string? screenshots)
    {
        const string password = "disposable test master password";
        var exit = 1;
        try
        {
            if (screenshots is not null) Directory.CreateDirectory(screenshots);
            await CaptureAsync(screenshots, "Erapkey-01-create-vault.png");
            Master.Text = password;
            ConfirmMaster.Text = "not the same password";
            await UnlockAsync();
            Check(!_unlocked && !File.Exists(_vaultPath), "mismatched confirmation");
            ConfirmMaster.Text = password;
            await UnlockAsync();
            Check(_unlocked && File.Exists(_vaultPath), "new encrypted vault");

            BeginEditor(createNew: true);
            NameInput.Text = "GitHub";
            AccountInput.Text = "alex@example.test";
            PasswordInput.Text = "disposable sample password";
            WebsiteInput.Text = "github.com";
            NotesInput.Text = "Test login for the Erapkey preview. No real credentials.";
            await SaveEntryAsync();
            Check(!_editing && ItemName.Text == "GitHub", "add login");

            var withTotp = _vault.Credentials.Single().Clone();
            // Public RFC-style seed used by fixtures only; never shown to the preview user.
            withTotp.Login.Totp = new TotpConfiguration { SecretBase32 = "JBSWY3DPEHPK3PXP" };
            await _vault.EditCredential(withTotp);

            foreach (var (name, site) in new[] { ("Google", "google.com"), ("Microsoft", "microsoft.com"),
                ("Apple", "apple.com"), ("DigitalOcean", "digitalocean.com"), ("Reddit", "reddit.com") })
            {
                var demo = Credential.CreateNew(CredentialType.Login);
                demo.NameField.Value = name;
                demo.Login.LoginField.Value = "alex@example.test";
                demo.Login.SiteField.Value = site;
                await _vault.AddCredential(demo);
            }
            LoadRows();
            Check(Entries.SelectedItem is EntryRow { Name: "GitHub" } && Count.Text == "6 items", "list and selection");
            Check(TotpCard.IsVisible && TotpCode.Text?.Length == 7, "TOTP from Core");
            await CaptureAsync(screenshots, "Erapkey-02-main.png");
            Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
            await CaptureAsync(screenshots, "Erapkey-05-dark.png");
            Application.Current!.RequestedThemeVariant = ThemeVariant.Light;

            Search.Text = "GitHub";
            await Task.Delay(150);
            Check(Count.Text == "1 item" && ItemName.Text == "GitHub", "search");
            BeginEditor(createNew: false);
            Check(_editing && Editor.IsVisible && PasswordInput.Text == "disposable sample password", "open editor");
            await CaptureAsync(screenshots, "Erapkey-03-edit.png");
            NotesInput.Text = "Verified after reopening the encrypted vault.";
            await SaveEntryAsync();
            Check(!_editing && Notes.Text == "Verified after reopening the encrypted vault.", "edit save");

            Width = 390;
            await Task.Delay(180);
            Check(_compact && ListPane.IsVisible && !DetailPane.IsVisible, "compact list");
            Entries.SelectedItem = ((IEnumerable<EntryRow>)Entries.ItemsSource!).Single(x => x.Name == "GitHub");
            Check(!ListPane.IsVisible && DetailPane.IsVisible && ItemName.Text == "GitHub", "compact detail");
            await CaptureAsync(screenshots, "Erapkey-04-compact.png");
            GoBack();
            Check(ListPane.IsVisible && !DetailPane.IsVisible, "compact back");

            Check(await LockAsync() && !Workspace.IsVisible && Entries.ItemsSource is null, "lock clears the list");
            Width = 1040;
            await CaptureAsync(screenshots, "Erapkey-06-unlock.png");
            Master.Text = "incorrect password";
            await UnlockAsync();
            Check(!_unlocked && !Workspace.IsVisible, "wrong password");
            Master.Text = password;
            await UnlockAsync();
            Check(_unlocked && _vault.Credentials.Single(x => x.NameField.Value == "GitHub").OtherField.Value ==
                "Verified after reopening the encrypted vault.", "reopen same window");
            Check(await LockAsync(), "lock again");

            var restarted = new CredentialsCryptoService(NullLogger<CredentialsCryptoService>.Instance, new CryptoService(),
                new AsyncKeyedLocker<string>(), null, _vaultPath, Path.Combine(scratch.FullName, "Backups"));
            Check(await restarted.LoadCredentialsAsync(password) == CredentialLoadResult.Loaded, "new service opens file");
            Check(restarted.Credentials.Single(x => x.NameField.Value == "GitHub").OtherField.Value ==
                "Verified after reopening the encrypted vault.", "new service reads persisted edit");
            await restarted.LockAsync();
            Console.WriteLine("PASS: create, reject wrong passwords, add, search, edit, narrow navigation, lock and reopen with a new Core service.");
            exit = 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); }
        finally
        {
            if (_unlocked) await LockAsync();
            scratch.Delete(recursive: true);
            desktop.Shutdown(exit);
        }
    }

    private async Task CaptureAsync(string? directory, string file)
    {
        if (directory is null) return;
        await Task.Delay(500);
        using var bitmap = this.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame.");
        bitmap.Save(Path.Combine(directory, file));
    }

    private static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException($"Failed: {scenario}");
    }
}
#endif
