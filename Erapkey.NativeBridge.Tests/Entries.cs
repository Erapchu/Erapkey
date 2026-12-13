using Erapkey.Core.Models;
using Erapkey.Core.Services;
using System.Text.Json;

namespace Erapkey.NativeBridge.Tests;

internal static class Entries
{
    public static Credential Login(string name, string site, string login, string password)
    {
        var entry = Credential.CreateNew();
        entry.NameField.Value = name;
        entry.Login.SiteField.Value = site;
        entry.Login.LoginField.Value = login;
        entry.Login.PasswordField.Value = password;
        entry.CreationTime = entry.LastModifiedTime = DateTime.UtcNow;
        return entry;
    }

    public static Credential Card(string name, string number, string expiry, string cvv, string pin)
    {
        var entry = Credential.CreateNew(CredentialType.Card);
        entry.NameField.Value = name;
        entry.Card.Number = number;
        entry.Card.Expiry = expiry;
        entry.Card.Cvv = cvv;
        entry.Card.Pin = pin;
        entry.CreationTime = entry.LastModifiedTime = DateTime.UtcNow;
        return entry;
    }

    /// <summary>Encrypts arbitrary vault JSON the way Core writes a vault file.</summary>
    public static void WriteVaultJson(string path, string password, string json)
    {
        using var document = JsonDocument.Parse(json);
        using var stream = File.Create(path);
        new CryptoService().EncryptToStream(document.RootElement, stream, password);
    }
}
