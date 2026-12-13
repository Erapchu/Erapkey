using Erapkey.Core.Models;
using Erapkey.Core.Services;
using System.Reflection;
using Xunit;

namespace Erapkey.NativeBridge.Tests;

/// <summary>One-time code setup, groups and the trash through the bridge (specs/ios/vault-entries).</summary>
[Collection(BridgeCollection.Name)]
public class GroupTrashCommandTests
{
    private const string Secret = "JBSWY3DPEHPK3PXP";

    private static Guid NewLogin(BridgeHarness bridge, string title, object? extra = null) =>
        bridge.Ok("entries.save", new { kind = "Login", title, login = extra ?? new { username = "me" } })!["entry"]!["id"]!.GetValue<Guid>();

    private static Guid[] ListedIds(BridgeHarness bridge) =>
        bridge.Ok("entries.list")!["items"]!.AsArray().Select(row => row!["id"]!.GetValue<Guid>()).ToArray();

    // ---- One-time codes ----

    [Fact]
    public void LinksAreReadWithoutGivingTheSecretBack()
    {
        using var bridge = new BridgeHarness();

        var preview = bridge.Ok("totp.parseLink", new
        {
            text = $"otpauth://totp/Example%20Co:alice@example.test?secret={Secret}&issuer=Example%20Co&digits=8&period=60&algorithm=SHA256",
        })!;

        Assert.Equal("Example Co", preview["issuer"]!.GetValue<string>());
        Assert.Equal("alice@example.test", preview["account"]!.GetValue<string>());
        Assert.Equal(8, preview["digits"]!.GetValue<int>());
        Assert.Equal(60, preview["period"]!.GetValue<int>());
        Assert.Equal("Sha256", preview["algorithm"]!.GetValue<string>());
        Assert.Equal(8, preview["code"]!.GetValue<string>().Length);
        Assert.DoesNotContain(Secret, preview.ToJsonString());
    }

    [Fact]
    public void BareSecretsAreAccepted()
    {
        using var bridge = new BridgeHarness();

        var preview = bridge.Ok("totp.parseLink", new { text = "jbsw y3dp ehpk 3pxp" })!;

        Assert.Null(preview["issuer"]);
        Assert.Equal(6, preview["digits"]!.GetValue<int>());
        Assert.Equal(30, preview["period"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("https://example.test/?secret=JBSWY3DPEHPK3PXP")]
    [InlineData("otpauth://hotp/Example:alice?secret=JBSWY3DPEHPK3PXP&counter=1")]
    [InlineData("otpauth://totp/Example:alice?secret=JBSWY3DPEHPK3PXP&digits=7")]
    [InlineData("not a key at all")]
    [InlineData("")]
    public void OtherTextIsRefused(string text)
    {
        using var bridge = new BridgeHarness();

        Assert.Equal("invalid_entry", bridge.Error("totp.parseLink", new { text }));
    }

    [Fact]
    public void SavingALinkSetsTheCodeAndAnEmptyTextRemovesIt()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        var id = NewLogin(bridge, "GitHub", new { username = "octo", password = "pw" });

        var entry = bridge.Ok("entries.save", new { id, login = new { totp = $"otpauth://totp/GitHub:octo?secret={Secret}&period=45" } })!["entry"]!;

        Assert.True(entry["login"]!["hasTotp"]!.GetValue<bool>());
        var stored = bridge.Session.Vaults.Vault.Credentials.Single(c => c.Id == id).Login;
        Assert.Equal(Secret, stored.Totp.SecretBase32);
        Assert.Equal(45, stored.Totp.PeriodSeconds);
        Assert.Equal("pw", stored.PasswordField.Value);
        Assert.Equal(45, bridge.Ok("totp.code", new { id })!["period"]!.GetValue<int>());

        entry = bridge.Ok("entries.save", new { id, login = new { totp = "" } })!["entry"]!;
        Assert.False(entry["login"]!["hasTotp"]!.GetValue<bool>());
        Assert.Equal("invalid_entry", bridge.Error("entries.save", new { id, login = new { totp = "https://example.test" } }));
    }

    // ---- Groups ----

    [Fact]
    public void GroupsAreCreatedRenamedAndKeepTheirIcon()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();

        var created = bridge.Ok("groups.save", new { name = "  Work  " })!;
        var id = created["id"]!.GetValue<Guid>();
        Assert.Equal("Work", created["name"]!.GetValue<string>());
        Assert.Equal("", created["icon"]!.GetValue<string>());

        var renamed = bridge.Ok("groups.save", new { id, name = "Office" })!;
        Assert.Equal("", renamed["icon"]!.GetValue<string>());

        var group = Assert.Single(bridge.Ok("entries.list")!["groups"]!.AsArray())!;
        Assert.Equal("Office", group["name"]!.GetValue<string>());
        Assert.Equal("invalid_entry", bridge.Error("groups.save", new { name = " " }));
        Assert.Equal("not_found", bridge.Error("groups.save", new { id = Guid.NewGuid(), name = "Gone" }));
    }

    [Fact]
    public void EntriesMoveBetweenGroupsAndOut()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        var work = bridge.Ok("groups.save", new { name = "Work" })!["id"]!.GetValue<Guid>();
        var first = NewLogin(bridge, "First");
        var second = NewLogin(bridge, "Second");

        bridge.Ok("entries.move", new { ids = new[] { first, second }, groupId = work });
        var inWork = bridge.Ok("entries.list", new { groupId = work })!["items"]!.AsArray();
        Assert.Equal(2, inWork.Count);

        bridge.Ok("entries.move", new { ids = new[] { first }, groupId = Guid.Empty });
        Assert.Equal([second], bridge.Ok("entries.list", new { groupId = work })!["items"]!.AsArray().Select(r => r!["id"]!.GetValue<Guid>()));
        Assert.Equal("not_found", bridge.Error("entries.move", new { ids = new[] { first }, groupId = Guid.NewGuid() }));
    }

    [Fact]
    public void DeletingAGroupKeepsItsEntriesWithoutAGroup()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        var work = bridge.Ok("groups.save", new { name = "Work" })!["id"]!.GetValue<Guid>();
        var id = bridge.Ok("entries.save", new { kind = "Login", title = "Jira", groupId = work })!["entry"]!["id"]!.GetValue<Guid>();

        bridge.Ok("groups.delete", new { id = work });

        var list = bridge.Ok("entries.list")!;
        Assert.Empty(list["groups"]!.AsArray());
        var row = Assert.Single(list["items"]!.AsArray())!;
        Assert.Equal(id, row["id"]!.GetValue<Guid>());
        Assert.Null(row["groupId"]);
        Assert.Equal("not_found", bridge.Error("groups.delete", new { id = work }));
    }

    // ---- Trash ----

    [Fact]
    public void TrashedEntriesLeaveTheListAndComeBackIntoTheirGroup()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        var work = bridge.Ok("groups.save", new { name = "Work" })!["id"]!.GetValue<Guid>();
        var id = bridge.Ok("entries.save", new { kind = "Login", title = "Jira", groupId = work })!["entry"]!["id"]!.GetValue<Guid>();

        bridge.Ok("entries.trash", new { id });

        Assert.Empty(ListedIds(bridge));
        Assert.Equal("not_found", bridge.Error("entries.get", new { id }));
        var trash = bridge.Ok("trash.list")!;
        Assert.Equal(30, trash["retentionDays"]!.GetValue<int>());
        var row = Assert.Single(trash["items"]!.AsArray())!;
        Assert.Equal("Jira", row["title"]!.GetValue<string>());
        Assert.Equal("Work", row["groupName"]!.GetValue<string>());
        Assert.Equal(TimeSpan.FromDays(30).TotalMilliseconds, row["purgeAt"]!.GetValue<long>() - row["deletedAt"]!.GetValue<long>());

        bridge.Ok("entries.restore", new { ids = new[] { id } });

        Assert.Empty(bridge.Ok("trash.list")!["items"]!.AsArray());
        Assert.Equal(work, bridge.Ok("entries.get", new { id })!["groupId"]!.GetValue<Guid>());
    }

    [Fact]
    public void RestoringIntoADeletedGroupLeavesTheEntryWithoutAGroup()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        var work = bridge.Ok("groups.save", new { name = "Work" })!["id"]!.GetValue<Guid>();
        var id = bridge.Ok("entries.save", new { kind = "Login", title = "Jira", groupId = work })!["entry"]!["id"]!.GetValue<Guid>();
        bridge.Ok("entries.trash", new { id });
        bridge.Ok("groups.delete", new { id = work });

        Assert.Null(Assert.Single(bridge.Ok("trash.list")!["items"]!.AsArray())!["groupName"]);
        bridge.Ok("entries.restore", new { ids = new[] { id } });

        Assert.Null(bridge.Ok("entries.get", new { id })!["groupId"]);
    }

    [Fact]
    public void PurgeDeletesOnlyEntriesInTheTrash()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        var kept = NewLogin(bridge, "Kept");
        var trashed = NewLogin(bridge, "Trashed");
        bridge.Ok("entries.trash", new { id = trashed });

        bridge.Ok("entries.purge", new { ids = new[] { kept, trashed } });

        Assert.Equal([kept], ListedIds(bridge));
        Assert.Empty(bridge.Ok("trash.list")!["items"]!.AsArray());
        Assert.DoesNotContain(bridge.Session.Vaults.Vault.Credentials, c => c.Id == trashed);
    }

    [Fact]
    public void ExpiredTrashIsPurgedAtUnlock()
    {
        Guid fresh, expired;
        using (var bridge = new BridgeHarness())
        {
            bridge.CreateVault();
            fresh = NewLogin(bridge, "Fresh");
            expired = NewLogin(bridge, "Expired");
            bridge.Ok("entries.trash", new { id = fresh });
            Age(bridge.Session.Vaults.Vault, expired, DateTimeOffset.UtcNow - TimeSpan.FromDays(31));
            Assert.Equal(2, bridge.Session.Vaults.Vault.TrashedCredentials.Count);
            bridge.Ok("session.lock");
        }

        using (var bridge = new BridgeHarness(clean: false))
        {
            bridge.Ok("session.unlock", new { password = BridgeHarness.Password });

            var row = Assert.Single(bridge.Ok("trash.list")!["items"]!.AsArray())!;
            Assert.Equal(fresh, row["id"]!.GetValue<Guid>());
            Assert.DoesNotContain(bridge.Session.Vaults.Vault.TrashedCredentials, t => t.Credential.Id == expired);
        }
    }

    [Fact]
    public void TrashAndGroupsNeedAnUnlockedVault()
    {
        using var bridge = new BridgeHarness();
        bridge.CreateVault();
        bridge.Ok("session.lock");

        Assert.Equal("locked", bridge.Error("trash.list"));
        Assert.Equal("locked", bridge.Error("groups.save", new { name = "Work" }));
        Assert.Equal("locked", bridge.Error("entries.trash", new { id = Guid.NewGuid() }));
    }

    /// <summary>Puts an entry into the trash as if it had been moved there at <paramref name="deletedAt"/>.</summary>
    private static void Age(CredentialsCryptoService vault, Guid id, DateTimeOffset deletedAt)
    {
        var update = typeof(CredentialsCryptoService).GetMethod("UpdateVault", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Func<PasswordVault, PasswordVault> trash = current => CredentialsCryptoService.MoveToTrash(current, id, deletedAt);
        ((Task)update.Invoke(vault, [trash])!).GetAwaiter().GetResult();
    }
}
