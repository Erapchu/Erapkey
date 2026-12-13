#if ERAPKEY_FIXTURE
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Erapkey.Core.Sessions;

namespace Erapkey.NativeBridge;

// Simulator test builds only (-p:ErapkeyFixture=true): a synthetic vault written through Core, so UI tests and
// screenshots run against real encryption. Release and device builds do not compile this file.
internal sealed partial class BridgeSession
{
    private async Task<object> SeedFixtureAsync(string password)
    {
        if (Vaults.VaultExists)
            throw new BridgeException(ErrorCodes.VaultExists, "The fixture is written only into an empty data folder.");

        Opened(await Vaults.CreateAsync(password).ConfigureAwait(false));
        var vault = Vaults.Vault;
        var now = DateTime.UtcNow;

        var work = new PasswordGroup(Guid.NewGuid(), "Work", null);
        await vault.SaveGroup(work, isNew: true).ConfigureAwait(false);

        var github = Login("GitHub", "github.example", "owner@example.test", "first-example-password", now.AddDays(-40));
        github.Login.Totp = new TotpConfiguration { SecretBase32 = "JBSWY3DPEHPK3PXP" };
        await vault.AddCredential(github, work.Id).ConfigureAwait(false);
        foreach (var next in new[] { "second-example-password", "current-example-password" })
        {
            var edited = Clone(github);
            edited.Login.PasswordField.Value = next;
            github = await vault.EditCredential(edited, work.Id, changeGroup: false).ConfigureAwait(false);
        }

        await vault.AddCredential(Login("Mail", "mail.example", "owner@example.test", "mail-example-password", now.AddDays(-20))).ConfigureAwait(false);
        await vault.AddCredential(Login("Home Wi-Fi", "router.example", "guest", "wifi-example-password", now.AddDays(-5))).ConfigureAwait(false);

        var card = Entry(CredentialType.Card, "Travel card", now.AddDays(-15));
        card.Card.Number = "4111111111111111";
        card.Card.Holder = "TEST HOLDER";
        card.Card.Expiry = "12/30";
        card.Card.Cvv = "123";
        card.Card.Pin = "0000";
        await vault.AddCredential(card).ConfigureAwait(false);

        var oldCard = Entry(CredentialType.Card, "Old card", now.AddDays(-400));
        oldCard.Card.Number = "5555555555554444";
        oldCard.Card.Expiry = "01/20";
        await vault.AddCredential(oldCard).ConfigureAwait(false);

        var (privateKey, publicKey) = SshKeys.GenerateEd25519("build@example.test");
        var key = Entry(CredentialType.SshKey, "Build key", now.AddDays(-30));
        key.SshKey.PrivateKey = privateKey;
        key.SshKey.PublicKey = publicKey;
        await vault.AddCredential(key, work.Id).ConfigureAwait(false);

        var host = Entry(CredentialType.Host, "Build server", now.AddDays(-30));
        host.Host.Hostname = "build.example";
        host.Host.Username = "deploy";
        host.Host.SshKeyId = key.Id;
        await vault.AddCredential(host, work.Id).ConfigureAwait(false);

        await Vaults.LockAsync().ConfigureAwait(false);
        return Empty.Instance;
    }

    private static Credential Login(string name, string site, string login, string password, DateTime created)
    {
        var entry = Entry(CredentialType.Login, name, created);
        entry.Login.SiteField.Value = site;
        entry.Login.LoginField.Value = login;
        entry.Login.PasswordField.Value = password;
        return entry;
    }

    private static Credential Entry(CredentialType type, string name, DateTime created)
    {
        var entry = Credential.CreateNew(type);
        entry.NameField.Value = name;
        entry.CreationTime = entry.LastModifiedTime = created;
        return entry;
    }

    private static Credential Clone(Credential credential) => credential.Clone();
}
#endif
