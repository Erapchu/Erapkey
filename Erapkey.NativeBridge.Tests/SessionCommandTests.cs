using Erapkey.Core.Models;
using Xunit;

namespace Erapkey.NativeBridge.Tests;

/// <summary>Session lifecycle and error envelopes (specs/ios/core-bridge, specs/ios/vault-access).</summary>
[Collection(BridgeCollection.Name)]
public class SessionCommandTests
{
    [Fact]
    public void AppInfoReportsContractVersionAndState()
    {
        using var bridge = new BridgeHarness();

        var info = bridge.Ok("app.info")!;

        Assert.Equal(Contract.Version, info["contractVersion"]!.GetValue<int>());
        Assert.False(info["vaultExists"]!.GetValue<bool>());
        Assert.False(info["unlocked"]!.GetValue<bool>());
        Assert.False(string.IsNullOrEmpty(info["coreVersion"]!.GetValue<string>()));
    }

    [Fact]
    public void UnknownCommandIsAnError()
    {
        using var bridge = new BridgeHarness();

        Assert.Equal("unknown_command", bridge.Error("entries.explode"));
    }

    [Fact]
    public void MalformedRequestIsAnErrorNotACrash()
    {
        using var bridge = new BridgeHarness();

        var response = System.Text.Json.Nodes.JsonNode.Parse(bridge.Session.Call("{not json"))!;

        Assert.False(response["ok"]!.GetValue<bool>());
        Assert.Equal("invalid_request", response["error"]!["code"]!.GetValue<string>());
    }

    [Fact]
    public void MissingArgumentsAreAnError()
    {
        using var bridge = new BridgeHarness();

        Assert.Equal("invalid_request", bridge.Error("vault.create"));
    }

    [Fact]
    public void UnlockWithoutVaultReportsNoVault()
    {
        using var bridge = new BridgeHarness();

        Assert.Equal("no_vault", bridge.Error("session.unlock", new { password = BridgeHarness.Password }));
    }

    [Fact]
    public void CreateRejectsAShortPassword()
    {
        using var bridge = new BridgeHarness();

        Assert.Equal("password_too_short", bridge.Error("vault.create", new { password = "short" }));
    }

    [Fact]
    public void CreateUnlocksAndEmitsStateEvent()
    {
        using var bridge = new BridgeHarness();

        bridge.CreateVault();

        var state = bridge.Ok("session.state")!;
        Assert.True(state["vaultExists"]!.GetValue<bool>());
        Assert.True(state["unlocked"]!.GetValue<bool>());
        var last = bridge.Events[^1];
        Assert.Equal("state", last["event"]!.GetValue<string>());
        Assert.True(last["unlocked"]!.GetValue<bool>());
    }

    [Fact]
    public void WrongPasswordKeepsTheVaultLocked()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        bridge.Ok("session.lock");

        Assert.Equal("wrong_password", bridge.Error("session.unlock", new { password = "not the password" }));
        Assert.False(bridge.Ok("session.state")!["unlocked"]!.GetValue<bool>());
    }

    [Fact]
    public void CommandsAfterLockReturnLocked()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();

        bridge.Ok("session.lock");

        Assert.Equal("locked", bridge.Error("entries.list"));
        Assert.Equal("locked", bridge.Error("entries.get", new { id = Guid.NewGuid() }));
        Assert.Equal("locked", bridge.Error("entries.reveal", new { id = Guid.NewGuid(), field = "password" }));
        Assert.False(bridge.Events[^1]["unlocked"]!.GetValue<bool>());
    }

    [Fact]
    public async Task LockClearsTheKeyOfTheUnlockedVault()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        var vault = bridge.Session.Vaults.Vault;

        bridge.Ok("session.lock");

        Assert.True(vault.IsLocked);
        Assert.Null(vault.CopyVaultKey());
        await Task.CompletedTask;
    }

    [Fact]
    public void UnlockAfterRestartSeesTheSameVault()
    {
        using (var first = new BridgeHarness())
        {
            first.CreateVault();
            first.Session.Vaults.Vault.AddCredential(Entries.Login("Mail", "mail.example", "me", "secret-1")).GetAwaiter().GetResult();
        }

        using var restarted = new BridgeHarness(clean: false);
        Assert.True(restarted.Ok("app.info")!["vaultExists"]!.GetValue<bool>());
        restarted.Ok("session.unlock", new { password = BridgeHarness.Password });

        Assert.Equal(1, restarted.Ok("entries.list")!["total"]!.GetValue<int>());
    }

    [Fact]
    public void ImportWithWrongPasswordKeepsNothing()
    {
        var source = Path.Combine(Path.GetTempPath(), "erapkey-import-" + Guid.NewGuid().ToString("N") + ".dat");
        try
        {
            using (var other = new BridgeHarness())
            {
                other.CreateVault();
                other.Ok("session.lock");
                File.Copy(Path.Combine(BridgeHarness.DataDirectory, "erapkey.dat"), source);
            }

            using var bridge = new BridgeHarness();
            Assert.Equal("wrong_password", bridge.Error("vault.import", new { path = source, password = "not the password" }));
            Assert.False(bridge.Ok("app.info")!["vaultExists"]!.GetValue<bool>());

            bridge.Ok("vault.import", new { path = source, password = BridgeHarness.Password });
            Assert.True(bridge.Ok("session.state")!["unlocked"]!.GetValue<bool>());
        }
        finally
        {
            File.Delete(source);
        }
    }

    [Fact]
    public void UnsupportedVaultVersionIsReported()
    {
        using var bridge = new BridgeHarness();
        var source = Path.Combine(BridgeHarness.DataDirectory, "newer.dat");
        // A vault file from a future format version written with the current crypto.
        Entries.WriteVaultJson(source, BridgeHarness.Password, "{\"Version\":999,\"Credentials\":[]}");

        Assert.Equal("unsupported_vault_version", bridge.Error("vault.import", new { path = source, password = BridgeHarness.Password }));
    }

    [Fact]
    public void FixtureIsAvailableOnlyInTestBuildsAndSeedsAllTypes()
    {
        using var bridge = new BridgeHarness();
        Assert.True(bridge.Ok("app.info")!["fixtureAvailable"]!.GetValue<bool>());

        bridge.Ok("debug.seedFixture", new { password = BridgeHarness.Password });
        Assert.False(bridge.Ok("session.state")!["unlocked"]!.GetValue<bool>());
        bridge.Ok("session.unlock", new { password = BridgeHarness.Password });

        var kinds = bridge.Ok("entries.list")!["items"]!.AsArray().Select(i => i!["kind"]!.GetValue<string>()).ToHashSet();
        Assert.Equal(new HashSet<string> { nameof(CredentialType.Login), nameof(CredentialType.Card), nameof(CredentialType.Host), nameof(CredentialType.SshKey) }, kinds);
        Assert.Equal("vault_exists", bridge.Error("debug.seedFixture", new { password = BridgeHarness.Password }));
    }
}
