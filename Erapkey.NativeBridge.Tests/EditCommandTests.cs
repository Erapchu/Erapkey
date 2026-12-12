using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Xunit;

namespace Erapkey.NativeBridge.Tests;

/// <summary>Creating and changing entries through the bridge (specs/ios/vault-entries, design Decision 7).</summary>
[Collection(BridgeCollection.Name)]
public class EditCommandTests
{
    private static Credential Stored(BridgeHarness bridge, Guid id) =>
        bridge.Session.Vaults.Vault.Credentials.Single(c => c.Id == id);

    [Fact]
    public void EditKeepsWhatThePatchLeavesOut()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        var login = Entries.Login("GitHub", "github.example", "octo", "first-password");
        login.AdditionalFields.Add(new PassField { Name = "Recovery codes", Value = "1111-2222" });
        login.Login.Totp = new TotpConfiguration { SecretBase32 = "JBSWY3DPEHPK3PXP" };
        login.CreationTime = login.LastModifiedTime = DateTime.UtcNow.AddDays(-10);
        bridge.Session.Vaults.Vault.AddCredential(login).GetAwaiter().GetResult();

        var saved = bridge.Ok("entries.save", new { id = login.Id, title = "GitHub work", login = new { password = "second-password" } })!["entry"]!;

        var stored = Stored(bridge, login.Id);
        Assert.Equal("GitHub work", saved["title"]!.GetValue<string>());
        Assert.Equal("octo", stored.Login.LoginField.Value);
        Assert.Equal("github.example", stored.Login.SiteField.Value);
        Assert.Equal("second-password", stored.Login.PasswordField.Value);
        Assert.Equal("JBSWY3DPEHPK3PXP", stored.Login.Totp.SecretBase32);
        Assert.Equal("1111-2222", Assert.Single(stored.AdditionalFields).Value);
        Assert.True(stored.LastModifiedTime > DateTime.UtcNow.AddMinutes(-1));
        Assert.True(stored.CreationTime < DateTime.UtcNow.AddDays(-9));
    }

    [Fact]
    public void PasswordChangesBuildTheHistory()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        var id = bridge.Ok("entries.save", new { kind = "Login", title = "Mail", login = new { password = "one" } })!["entry"]!["id"]!.GetValue<Guid>();

        bridge.Ok("entries.save", new { id, login = new { password = "two" } });
        var entry = bridge.Ok("entries.save", new { id, login = new { password = "three" } })!["entry"]!;

        var history = entry["login"]!["history"]!.AsArray();
        Assert.Equal(2, history.Count);
        var revealed = history.Select(h => bridge.Ok("entries.reveal", new { id, field = "history", index = h!["index"]!.GetValue<int>() })!["value"]!.GetValue<string>());
        Assert.Equal(["two", "one"], revealed);
        Assert.Equal("three", bridge.Ok("entries.reveal", new { id, field = "password" })!["value"]!.GetValue<string>());
    }

    [Fact]
    public void NewEntriesGetBothTimes()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();

        var entry = bridge.Ok("entries.save", new { kind = "Login", title = "  Bank  " })!["entry"]!;

        Assert.Equal("Bank", entry["title"]!.GetValue<string>());
        Assert.Equal(entry["createdAt"]!.GetValue<long>(), entry["modifiedAt"]!.GetValue<long>());
        Assert.True(entry["createdAt"]!.GetValue<long>() > DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeMilliseconds());
    }

    [Fact]
    public void CardNumbersAreStoredGroupedAndBrandUnknownMeansDetect()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();

        var id = bridge.Ok("entries.save", new
        {
            kind = "Card",
            title = "Travel",
            card = new { number = "4111111111111111", expiry = "12/30", cvv = "987", brand = "Mir" },
        })!["entry"]!["id"]!.GetValue<Guid>();
        Assert.Equal(CardBrand.Mir, Stored(bridge, id).Card.Brand);

        var card = bridge.Ok("entries.save", new { id, card = new { brand = "Unknown" } })!["entry"]!["card"]!;

        Assert.Equal("4111 1111 1111 1111", Stored(bridge, id).Card.Number);
        Assert.Null(Stored(bridge, id).Card.Brand);
        Assert.Equal("Visa", card["brand"]!.GetValue<string>());
        Assert.Equal("987", Stored(bridge, id).Card.Cvv);
    }

    [Fact]
    public void HostLinksAndUnlinksAKey()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        var generated = bridge.Ok("ssh.generate", new { comment = "build@example.test" })!;
        var keyId = bridge.Ok("entries.save", new
        {
            kind = "SshKey",
            title = "Build key",
            sshKey = new { privateKey = generated["privateKey"]!.GetValue<string>() },
        })!["entry"]!["id"]!.GetValue<Guid>();

        var hostId = bridge.Ok("entries.save", new
        {
            kind = "Host",
            title = "Build server",
            host = new { hostname = "build.example", port = 2222, username = "ci", sshKeyId = keyId },
        })!["entry"]!["id"]!.GetValue<Guid>();
        Assert.Equal("Build key", bridge.Ok("entries.get", new { id = hostId })!["host"]!["sshKeyTitle"]!.GetValue<string>());

        var host = bridge.Ok("entries.save", new { id = hostId, host = new { port = 22, sshKeyId = Guid.Empty } })!["entry"]!["host"]!;

        Assert.Null(host["sshKeyId"]);
        Assert.Equal(22, host["port"]!.GetValue<int>());
        Assert.Null(Stored(bridge, hostId).Host.Port);
        Assert.Equal("ci", Stored(bridge, hostId).Host.Username);
    }

    [Fact]
    public void PastedPrivateKeyGetsItsPublicKey()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        var (privateKey, publicKey) = SshKeys.GenerateEd25519("me@example.test");

        var key = bridge.Ok("entries.save", new { kind = "SshKey", title = "Laptop", sshKey = new { privateKey } })!["entry"]!["sshKey"]!;

        // The comment is not inside the private key, so the public key read from it has none.
        Assert.Equal(string.Join(' ', publicKey.Split(' ').Take(2)), key["publicKey"]!.GetValue<string>());
        Assert.Equal("ssh-ed25519", key["keyType"]!.GetValue<string>());
    }

    [Fact]
    public void GeneratedKeysAreEd25519()
    {
        using var bridge = new BridgeHarness();

        var key = bridge.Ok("ssh.generate", new { comment = "phone" })!;

        Assert.Contains("OPENSSH PRIVATE KEY", key["privateKey"]!.GetValue<string>());
        Assert.EndsWith(" phone", key["publicKey"]!.GetValue<string>());
        Assert.StartsWith("SHA256:", key["fingerprint"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("4111 1111 1111 1111", "Visa", true)]
    [InlineData("4111 1111 1111 1112", "Visa", false)]
    [InlineData("2200 0000 0000 0004", "Mir", true)]
    [InlineData("", "Unknown", false)]
    public void CardCheckGivesBrandAndChecksum(string number, string brand, bool valid)
    {
        using var bridge = new BridgeHarness();

        var check = bridge.Ok("card.check", new { number })!;

        Assert.Equal(brand, check["brand"]!.GetValue<string>());
        Assert.Equal(valid, check["valid"]!.GetValue<bool>());
    }

    [Fact]
    public void InvalidPatchesAreRefusedWithAReason()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        var id = bridge.Ok("entries.save", new { kind = "Host", title = "Router" })!["entry"]!["id"]!.GetValue<Guid>();

        Assert.Equal("invalid_entry", bridge.Error("entries.save", new { kind = "Login", title = " " }));
        Assert.Equal("invalid_entry", bridge.Error("entries.save", new { title = "No kind" }));
        Assert.Equal("invalid_entry", bridge.Error("entries.save", new { id, kind = "Login" }));
        Assert.Equal("invalid_entry", bridge.Error("entries.save", new { id, host = new { port = 70000 } }));
        Assert.Equal("not_found", bridge.Error("entries.save", new { id = Guid.NewGuid(), title = "Gone" }));
        Assert.Equal("not_found", bridge.Error("entries.save", new { kind = "Login", title = "X", groupId = Guid.NewGuid() }));
        Assert.Equal("Router", Stored(bridge, id).NameField.Value);
    }

    [Fact]
    public void SavingNeedsAnUnlockedVault()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        bridge.Ok("session.lock");

        Assert.Equal("locked", bridge.Error("entries.save", new { kind = "Login", title = "X" }));
    }
}
