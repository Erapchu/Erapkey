using AsyncKeyedLock;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Erapkey.Core.Services.Passkeys;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Erapkey.Core.Tests
{
    /// <summary>Passkeys in the vault: saving, removing, merge on sync, backup restore and editing the entry.</summary>
    public sealed class PasskeyMergeTests : IDisposable
    {
        private static readonly DateTime T0 = new(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
        private readonly string _root = Path.Combine(Path.GetTempPath(), "ErapkeyTests", Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException) { }
        }

        private static PasskeyData NewPasskey(string rpId = "github.com", byte[] userHandle = null, DateTimeOffset? at = null) =>
            PasskeyAuthenticator.Create(rpId, null, new PasskeyUser(userHandle ?? [1, 2, 3], "alice", "Alice"), false, at ?? T0).Passkey;

        private static Credential NewLogin(string name, DateTime modified, params PasskeyData[] passkeys)
        {
            var credential = Credential.CreateNew();
            credential.NameField.Value = name;
            credential.LastModifiedTime = modified;
            credential.CreationTime = T0;
            credential.Login.Passkeys = passkeys;
            return credential;
        }

        private static Credential Copy(Credential credential, string name, DateTime modified, params PasskeyData[] passkeys)
        {
            var copy = credential.Clone();
            copy.NameField.Value = name;
            copy.LastModifiedTime = modified;
            copy.Login.Passkeys = passkeys;
            return copy;
        }

        private static PasswordVault Merge(PasswordVault local, PasswordVault incoming) =>
            CredentialsCryptoService.MergeVaults(local, incoming, CredentialsMergeResult.SuccessMergeResult);

        [Fact]
        public void PasskeyCreatedOnAnotherDevice_SurvivesALaterEditHere()
        {
            var passkey = NewPasskey();
            var original = NewLogin("GitHub", T0);
            var local = new PasswordVault { Credentials = [Copy(original, "GitHub (renamed)", T0.AddHours(2))] };
            var incoming = new PasswordVault { Credentials = [Copy(original, "GitHub", T0.AddHours(1), passkey)] };

            var merged = Assert.Single(Merge(local, incoming).Credentials);

            Assert.Equal("GitHub (renamed)", merged.NameField.Value);
            Assert.Same(passkey, Assert.Single(merged.Login.Passkeys));

            // And the other way round: the device with the passkey keeps it when the rename wins.
            var reverse = Assert.Single(Merge(incoming, local).Credentials);
            Assert.Equal("GitHub (renamed)", reverse.NameField.Value);
            Assert.Same(passkey, Assert.Single(reverse.Login.Passkeys));
        }

        [Fact]
        public void Removal_WinsOverAnOlderLiveCopy_AndALaterChangeWinsOverRemoval()
        {
            var passkey = NewPasskey(at: T0);
            var original = NewLogin("GitHub", T0, passkey);
            var removed = passkey.ToTombstone(T0.AddHours(1));
            var local = new PasswordVault { Credentials = [Copy(original, "GitHub", T0, passkey)] };
            var incoming = new PasswordVault { Credentials = [Copy(original, "GitHub", T0, removed)] };

            Assert.False(Assert.Single(Assert.Single(Merge(local, incoming).Credentials).Login.Passkeys).IsLive);
            Assert.False(Assert.Single(Assert.Single(Merge(incoming, local).Credentials).Login.Passkeys).IsLive);

            // Same time: the removal wins too.
            var tie = new PasswordVault { Credentials = [Copy(original, "GitHub", T0, passkey.ToTombstone(T0))] };
            Assert.False(Assert.Single(Assert.Single(Merge(local, tie).Credentials).Login.Passkeys).IsLive);
        }

        [Fact]
        public void SameVaults_MergeWithoutChanges()
        {
            var vault = new PasswordVault { Credentials = [NewLogin("GitHub", T0, NewPasskey())] };
            var copy = new PasswordVault { Credentials = [vault.Credentials[0].Clone()] };

            Assert.Same(vault, Merge(vault, copy));
        }

        [Fact]
        public void SavePasskey_WithoutALogin_CreatesOne()
        {
            var passkey = NewPasskey() with { RpName = "GitHub" };

            var vault = CredentialsCryptoService.SavePasskey(new PasswordVault(), passkey, null, T0, out var saved);

            var credential = Assert.Single(vault.Credentials);
            Assert.Same(saved, credential);
            Assert.Equal(CredentialType.Login, credential.Type);
            Assert.Equal("GitHub", credential.NameField.Value);
            Assert.Equal("alice", credential.Login.LoginField.Value);
            Assert.Equal("https://github.com", credential.Login.SiteField.Value);
            Assert.Equal(passkey.CredentialId, Assert.Single(credential.Login.Passkeys).CredentialId);
        }

        [Fact]
        public void SavePasskey_ForTheSameAccount_ReplacesTheOldOneInItsLogin()
        {
            var old = NewPasskey(at: T0);
            var login = NewLogin("GitHub", T0, old);
            var vault = new PasswordVault { Credentials = [login] };
            var recreated = NewPasskey(at: T0.AddDays(1));

            vault = CredentialsCryptoService.SavePasskey(vault, recreated, null, T0.AddDays(1), out var saved);

            Assert.Equal(login.Id, saved.Id);
            Assert.Equal(T0.AddDays(1), saved.LastModifiedTime);
            var passkeys = Assert.Single(vault.Credentials).Login.Passkeys;
            Assert.Equal(2, passkeys.Count);
            Assert.False(passkeys[0].IsLive);
            Assert.True(passkeys[1].IsLive);
            Assert.Equal(recreated.CredentialId, Assert.Single(PasskeyLookup.Find(vault.Credentials, "github.com")).Passkey.CredentialId);
        }

        [Fact]
        public void SavePasskey_IntoAChosenLogin_AndRemove()
        {
            var login = NewLogin("GitHub", T0);
            var vault = new PasswordVault { Credentials = [login] };
            var passkey = NewPasskey();

            vault = CredentialsCryptoService.SavePasskey(vault, passkey, login.Id, T0.AddHours(1), out _);
            Assert.True(Assert.Single(Assert.Single(vault.Credentials).Login.Passkeys).IsLive);

            vault = CredentialsCryptoService.RemovePasskey(vault, login.Id, passkey.CredentialId, T0.AddHours(2));
            var tombstone = Assert.Single(Assert.Single(vault.Credentials).Login.Passkeys);
            Assert.False(tombstone.IsLive);
            Assert.Null(tombstone.PrivateKey);
            Assert.Equal(T0.AddHours(2), tombstone.ModifiedAt);
            Assert.Empty(PasskeyLookup.Find(vault.Credentials, "github.com"));

            var card = Credential.CreateNew(CredentialType.Card);
            Assert.Throws<InvalidOperationException>(() => CredentialsCryptoService.SavePasskey(
                new PasswordVault { Credentials = [card] }, NewPasskey(), card.Id, T0, out _));
        }

        [Fact]
        public void RestoringABackup_KeepsCurrentPasskeys_AndBringsBackRemovedOnes()
        {
            var kept = NewPasskey(userHandle: [1]);
            var added = NewPasskey(userHandle: [2]);
            var original = NewLogin("GitHub", T0, kept);
            var backup = new PasswordVault { Credentials = [original] };
            var current = new PasswordVault
            {
                Credentials = [Copy(original, "GitHub", T0.AddHours(1), kept.ToTombstone(T0.AddHours(1)), added)]
            };
            var now = new DateTimeOffset(T0.AddDays(1));

            var restored = CredentialsCryptoService.ApplyBackup(current, backup, now, out var result);

            Assert.True(result.AnyChanges);
            var passkeys = Assert.Single(restored.Credentials).Login.Passkeys;
            Assert.Equal(2, passkeys.Count);
            Assert.All(passkeys, passkey => Assert.True(passkey.IsLive));
            Assert.Equal(now, passkeys.Single(passkey => passkey.HasId(kept.CredentialId)).ModifiedAt);

            // Nothing to bring back: the backup does not touch the entry.
            var unchanged = new PasswordVault { Credentials = [Copy(original, "GitHub", T0.AddHours(1), kept, added)] };
            Assert.Same(unchanged, CredentialsCryptoService.ApplyBackup(unchanged, backup, now, out _));
        }

        [Fact]
        public async Task EditingAnEntry_KeepsPasskeysSavedMeanwhile_AndTheyAreWrittenToTheFile()
        {
            const string password = "passkeys test password";

            var service = NewService();
            await service.LoadCredentialsAsync(password, allowCreate: true);
            var login = NewLogin("GitHub", T0);
            await service.AddCredential(login);
            var editor = service.Credentials.Single().Clone(); // opened before the passkey was saved

            var passkey = NewPasskey();
            await service.SavePasskey(passkey, login.Id);
            editor.NameField.Value = "GitHub (work)";
            await service.EditCredential(editor);

            var restarted = NewService();
            Assert.Equal(CredentialLoadResult.Loaded, await restarted.LoadCredentialsAsync(password));
            var saved = Assert.Single(restarted.Credentials);
            Assert.Equal("GitHub (work)", saved.NameField.Value);
            var savedPasskey = Assert.Single(saved.Login.Passkeys);
            Assert.Equal(passkey.CredentialId, savedPasskey.CredentialId);
            Assert.Equal(passkey.PrivateKey, savedPasskey.PrivateKey);
            Assert.Equal(passkey.UserHandle, savedPasskey.UserHandle);
            Assert.Equal(passkey.RpId, savedPasskey.RpId);
            Assert.Equal(PasskeyData.Es256, savedPasskey.Algorithm);
        }

        [Fact]
        public async Task RemovedPasskey_AllowsRegistrationWithTheSameExcludeList()
        {
            const string password = "passkeys test password";
            var vault = NewService();
            await vault.LoadCredentialsAsync(password, allowCreate: true);
            var login = NewLogin("GitHub", T0);
            login.Login.PasswordField.Value = "original password";
            await vault.AddCredential(login);
            var oldKey = NewPasskey();
            await vault.SavePasskey(oldKey, login.Id);
            await vault.SavePasskey(NewPasskey(userHandle: [4, 5, 6]), login.Id);

            var newKey = NewPasskey();
            byte[][] excludedIds = [oldKey.CredentialId];
            await Assert.ThrowsAsync<PasskeyExcludedException>(() => vault.SavePasskey(newKey, login.Id, excludedIds));
            await vault.RemovePasskey(login.Id, oldKey.CredentialId);

            var reopenedVault = NewService();
            Assert.Equal(CredentialLoadResult.Loaded, await reopenedVault.LoadCredentialsAsync(password));
            var saved = await reopenedVault.SavePasskey(newKey, login.Id, excludedIds);

            Assert.Equal("original password", saved.Login.PasswordField.Value);
            Assert.Null(Assert.Single(saved.Login.Passkeys, key => key.HasId(oldKey.CredentialId)).PrivateKey);
            Assert.Equal(2, saved.Login.Passkeys.Count(key => key.IsLive));
            Assert.Contains(saved.Login.Passkeys, key => key.IsLive && key.HasId(newKey.CredentialId));
        }

        private CredentialsCryptoService NewService()
        {
            Directory.CreateDirectory(_root);
            return new(NullLogger<CredentialsCryptoService>.Instance, new CryptoService(), new AsyncKeyedLocker<string>(),
                new NoObserver(), Path.Combine(_root, "erapkey.dat"), Path.Combine(_root, "Backups"));
        }

        private sealed class NoObserver : IVaultKeyObserver
        {
            public void OnMasterPasswordEntered(ReadOnlySpan<byte> vaultKey) { }
        }
    }
}
