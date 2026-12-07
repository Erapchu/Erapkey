using Erapkey.Core.Models;

namespace Erapkey.WinUI;

internal static class SampleEntries
{
    public static IEnumerable<Credential> Create()
    {
        yield return Login("GitHub", "andrei@example.test", "https://github.com", "Demo account for comparing the desktop layouts.");
        yield return Login("Home server", "admin@example.test", "https://server.example.test", "");
        yield return Login("Mail", "andrei@example.test", "https://mail.example.test", "");
        yield return Login("Steam", "player@example.test", "https://store.steampowered.com", "");
        yield return Login("Work portal", "demo@example.test", "https://work.example.test", "");
    }

    private static Credential Login(string name, string account, string site, string notes)
    {
        var entry = Credential.CreateNew(CredentialType.Login);
        entry.NameField.Value = name;
        entry.Login.LoginField.Value = account;
        entry.Login.SiteField.Value = site;
        entry.Login.PasswordField.Value = "Synthetic-only!";
        entry.OtherField.Value = notes;
        return entry;
    }
}
