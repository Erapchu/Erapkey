using Erapkey.Core.Models;
using Erapkey.Core.Services;
using System.Text.Json.Nodes;
using Xunit;

namespace Erapkey.NativeBridge.Tests;

/// <summary>Reading entries through the bridge (specs/ios/core-bridge, specs/ios/vault-entries).</summary>
[Collection(BridgeCollection.Name)]
public class EntryCommandTests
{
    private static readonly string[] Secrets =
        ["login-secret-1", "4111111111111111", "987", "4321", "PRIVATE-KEY-TEXT", "JBSWY3DPEHPK3PXP"];

    private static (BridgeHarness Bridge, Credential Login, Credential Card) Seeded()
    {
        var bridge = new BridgeHarness();
        bridge.CreateVault();
        var vault = bridge.Session.Vaults.Vault;
        var login = Entries.Login("GitHub", "github.example", "octo", "login-secret-1");
        login.Login.Totp = new TotpConfiguration { SecretBase32 = "JBSWY3DPEHPK3PXP" };
        var card = Entries.Card("Travel card", "4111111111111111", "12/30", "987", "4321");
        var key = Credential.CreateNew(CredentialType.SshKey);
        key.NameField.Value = "Build key";
        key.SshKey.PrivateKey = "PRIVATE-KEY-TEXT";
        key.SshKey.PublicKey = SshKeys.GenerateEd25519("build@example.test").PublicKey;
        vault.AddCredential(login).GetAwaiter().GetResult();
        vault.AddCredential(card).GetAwaiter().GetResult();
        vault.AddCredential(key).GetAwaiter().GetResult();
        vault.AddCredential(Entries.Login("Mail", "mail.example", "me", "mail-secret")).GetAwaiter().GetResult();
        return (bridge, login, card);
    }

    [Fact]
    public void ListCarriesNoSecrets()
    {
        var (bridge, _, _) = Seeded();
        using var _bridge = bridge;

        var json = bridge.Ok("entries.list")!.ToJsonString();

        foreach (var secret in Secrets)
            Assert.DoesNotContain(secret, json);
        Assert.Contains("1111", json); // the masked card number shows its last digits
    }

    [Fact]
    public void ListIsSortedByNameWithInitialHeaders()
    {
        var (bridge, _, _) = Seeded();
        using var _bridge = bridge;

        var items = bridge.Ok("entries.list")!["items"]!.AsArray();

        Assert.Equal(["Build key", "GitHub", "Mail", "Travel card"], items.Select(i => i!["title"]!.GetValue<string>()));
        Assert.Equal(["B", "G", "M", "T"], items.Select(i => i!["header"]!.GetValue<string>()));
    }

    [Fact]
    public void SearchMatchesWebsiteAndUsername()
    {
        var (bridge, login, _) = Seeded();
        using var _bridge = bridge;

        var bySite = bridge.Ok("entries.list", new { query = "github" })!["items"]!.AsArray();
        var byUser = bridge.Ok("entries.list", new { query = "OCTO" })!["items"]!.AsArray();

        Assert.Equal(login.Id, Assert.Single(bySite)!["id"]!.GetValue<Guid>());
        Assert.Equal(login.Id, Assert.Single(byUser)!["id"]!.GetValue<Guid>());
    }

    [Fact]
    public void SortChoiceIsPersistedAcrossSessions()
    {
        var (bridge, _, _) = Seeded();
        using (bridge)
        {
            bridge.Ok("settings.set", new { sort = "Name", order = "Descending" });
            Assert.Equal("Travel card", bridge.Ok("entries.list")!["items"]![0]!["title"]!.GetValue<string>());
        }

        using var restarted = new BridgeHarness(clean: false);
        var settings = restarted.Ok("settings.get")!;
        Assert.Equal("Descending", settings["order"]!.GetValue<string>());
    }

    [Fact]
    public void DetailsHideSecretsButSayTheyExist()
    {
        var (bridge, login, card) = Seeded();
        using var _bridge = bridge;

        var loginDetail = bridge.Ok("entries.get", new { id = login.Id })!;
        var cardDetail = bridge.Ok("entries.get", new { id = card.Id })!;

        Assert.Equal("octo", loginDetail["login"]!["username"]!.GetValue<string>());
        Assert.True(loginDetail["login"]!["hasPassword"]!.GetValue<bool>());
        Assert.True(loginDetail["login"]!["hasTotp"]!.GetValue<bool>());
        Assert.True(cardDetail["card"]!["hasCvv"]!.GetValue<bool>());
        Assert.Equal("Visa", cardDetail["card"]!["brand"]!.GetValue<string>());
        foreach (var secret in Secrets)
        {
            Assert.DoesNotContain(secret, loginDetail.ToJsonString());
            Assert.DoesNotContain(secret, cardDetail.ToJsonString());
        }
    }

    [Fact]
    public void ExpiredCardIsMarked()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        var old = Entries.Card("Old card", "5555555555554444", "01/20", "", "");
        bridge.Session.Vaults.Vault.AddCredential(old).GetAwaiter().GetResult();

        var card = bridge.Ok("entries.get", new { id = old.Id })!["card"]!;

        Assert.True(card["expired"]!.GetValue<bool>());
        Assert.False(card["numberLooksWrong"]!.GetValue<bool>());
    }

    [Fact]
    public void RevealReturnsOnlyTheAskedField()
    {
        var (bridge, login, card) = Seeded();
        using var _bridge = bridge;

        Assert.Equal("login-secret-1", bridge.Ok("entries.reveal", new { id = login.Id, field = "password" })!["value"]!.GetValue<string>());
        Assert.Equal("987", bridge.Ok("entries.reveal", new { id = card.Id, field = "cvv" })!["value"]!.GetValue<string>());
        Assert.Equal("invalid_request", bridge.Error("entries.reveal", new { id = login.Id, field = "everything" }));
        Assert.Equal("not_found", bridge.Error("entries.reveal", new { id = Guid.NewGuid(), field = "password" }));
    }

    [Fact]
    public void PasswordHistoryIsListedNewestFirstAndRevealable()
    {
        var (bridge, login, _) = Seeded();
        using var _bridge = bridge;
        var vault = bridge.Session.Vaults.Vault;
        foreach (var next in new[] { "login-secret-2", "login-secret-3" })
        {
            var edited = vault.Credentials.Single(c => c.Id == login.Id).Clone();
            edited.Login.PasswordField.Value = next;
            vault.EditCredential(edited).GetAwaiter().GetResult();
        }

        var history = bridge.Ok("entries.get", new { id = login.Id })!["login"]!["history"]!.AsArray();

        Assert.Equal(2, history.Count);
        var newest = history[0]!["index"]!.GetValue<int>();
        Assert.Equal("login-secret-2", bridge.Ok("entries.reveal", new { id = login.Id, field = "history", index = newest })!["value"]!.GetValue<string>());
    }

    [Fact]
    public void TotpCodeMatchesCore()
    {
        var (bridge, login, _) = Seeded();
        using var _bridge = bridge;

        var code = bridge.Ok("totp.code", new { id = login.Id })!;

        Assert.Matches("^[0-9]{6}$", code["code"]!.GetValue<string>());
        Assert.InRange(code["secondsLeft"]!.GetValue<int>(), 1, 30);
        Assert.Equal(30, code["period"]!.GetValue<int>());
        Assert.Equal("not_found", bridge.Error("totp.code", new { id = Guid.NewGuid() }));
    }

    [Fact]
    public void TotpCodeIsTheCodeOfTheStoredSecret()
    {
        var (bridge, login, _) = Seeded();
        using var _bridge = bridge;

        // Retry when the call straddles a period boundary.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.True(TotpService.TryGetCode(login.Login.Totp, DateTime.UtcNow, out var before, out _));
            var code = bridge.Ok("totp.code", new { id = login.Id })!["code"]!.GetValue<string>();
            Assert.True(TotpService.TryGetCode(login.Login.Totp, DateTime.UtcNow, out var after, out _));
            if (before != after)
                continue;
            Assert.Equal(before, code);
            return;
        }
        Assert.Fail("Every attempt crossed a period boundary.");
    }

    [Theory]
    [InlineData(59, "94287082")]
    [InlineData(1111111109, "07081804")]
    [InlineData(1234567890, "89005924")]
    public void CoreTotpMatchesTheRfc6238Vectors(long unixSeconds, string expected)
    {
        // RFC 6238 appendix B, SHA-1, secret "12345678901234567890".
        var configuration = new TotpConfiguration { SecretBase32 = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", Digits = 8 };

        Assert.True(TotpService.TryGetCode(configuration, DateTime.UnixEpoch.AddSeconds(unixSeconds), out var code, out _));

        Assert.Equal(expected, code);
    }

    [Fact]
    public void GroupFilterAndGroupsAreReturned()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        var vault = bridge.Session.Vaults.Vault;
        var work = new PasswordGroup(Guid.NewGuid(), "Work", null);
        vault.SaveGroup(work, isNew: true).GetAwaiter().GetResult();
        var github = Entries.Login("GitHub", "github.example", "octo", "x");
        vault.AddCredential(github, work.Id).GetAwaiter().GetResult();
        vault.AddCredential(Entries.Login("Mail", "mail.example", "me", "y")).GetAwaiter().GetResult();

        var all = bridge.Ok("entries.list")!;
        var filtered = bridge.Ok("entries.list", new { groupId = work.Id })!;

        Assert.Equal("Work", Assert.Single(all["groups"]!.AsArray())!["name"]!.GetValue<string>());
        Assert.Equal(github.Id, Assert.Single(filtered["items"]!.AsArray())!["id"]!.GetValue<Guid>());
        Assert.Equal(work.Id, filtered["items"]![0]!["groupId"]!.GetValue<Guid>());
    }
}
