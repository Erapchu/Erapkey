using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Erapkey.Core.Sessions
{
    /// <summary>How an attempt to open the vault ended.</summary>
    public enum VaultOpenResult
    {
        Opened,
        /// <summary>The password does not open the vault, or the file is not a vault.</summary>
        WrongPassword,
        /// <summary>The vault was written by a newer Erapkey; nothing was changed.</summary>
        NewerVersion,
        /// <summary>There is no vault to unlock yet.</summary>
        NoVault,
        /// <summary>Create or import was asked for while a vault already exists.</summary>
        VaultExists,
        /// <summary>The master password is shorter than <see cref="VaultSession.MinimumPasswordLength"/>.</summary>
        PasswordTooShort,
        /// <summary>The stored vault key no longer opens the vault (quick unlock after a password change elsewhere).</summary>
        WrongKey,
    }

    /// <summary>An entry in the trash: when it was moved there and when it is deleted for good.</summary>
    public sealed record TrashEntry(Credential Credential, DateTimeOffset DeletedAt, DateTimeOffset PurgeAt);

    /// <summary>The vault is locked; the command needs an unlocked vault.</summary>
    public sealed class VaultLockedException() : InvalidOperationException("The vault is locked.");

    /// <summary>
    /// One vault on a device for a host without view models of its own (the iPhone app): creating, importing,
    /// unlocking and locking it. Each unlock gets its own service scope, so a lock drops the decrypted vault, the key
    /// and the sync of that unlock together. Thread-safe: commands may arrive from several threads, and a lock may
    /// interrupt a running sync.
    /// </summary>
    public sealed class VaultSession : IAsyncDisposable
    {
        /// <summary>Shortest master password accepted, as in the Windows app.</summary>
        public const int MinimumPasswordLength = 8;

        /// <summary>Largest vault file accepted for import.</summary>
        internal const long MaxImportSize = 64L * 1024 * 1024;

        private readonly IServiceScopeFactory _scopes;
        private readonly string _vaultPath;
        private readonly ILogger<VaultSession> _logger;
        private readonly SemaphoreSlim _transition = new(1, 1);
        private volatile Unlock _current;

        /// <param name="scopes">Creates the scope of one unlock; it must provide <see cref="CredentialsCryptoService"/>
        /// for <paramref name="vaultPath"/>, <see cref="SyncService"/> and <see cref="CryptoService"/>.</param>
        public VaultSession(IServiceScopeFactory scopes, string vaultPath, ILogger<VaultSession> logger)
        {
            _scopes = scopes ?? throw new ArgumentNullException(nameof(scopes));
            _vaultPath = vaultPath ?? throw new ArgumentNullException(nameof(vaultPath));
            _logger = logger;
        }

        /// <summary>Raised after the vault opened or locked.</summary>
        public event Action StateChanged;

        public bool VaultExists => File.Exists(_vaultPath);

        public bool IsUnlocked => _current is not null;

        /// <summary>The vault of the current unlock.</summary>
        /// <exception cref="VaultLockedException">The vault is locked.</exception>
        public CredentialsCryptoService Vault => (_current ?? throw new VaultLockedException()).Vault;

        /// <summary>The sync of the current unlock.</summary>
        /// <exception cref="VaultLockedException">The vault is locked.</exception>
        public SyncService Sync => (_current ?? throw new VaultLockedException()).Sync;

        /// <summary>Services of the current unlock, for what this class does not wrap.</summary>
        /// <exception cref="VaultLockedException">The vault is locked.</exception>
        public IServiceProvider Services => (_current ?? throw new VaultLockedException()).Scope.ServiceProvider;

        /// <summary>Creates an empty vault with <paramref name="password"/> and opens it.</summary>
        public async Task<VaultOpenResult> CreateAsync(string password)
        {
            if (!IsLongEnough(password))
                return VaultOpenResult.PasswordTooShort;

            await _transition.WaitAsync().ConfigureAwait(false);
            try
            {
                if (VaultExists)
                    return VaultOpenResult.VaultExists;
                return await OpenAsync(vault => vault.LoadCredentialsAsync(password, allowCreate: true)).ConfigureAwait(false);
            }
            finally
            {
                _transition.Release();
            }
        }

        /// <summary>Opens the vault with its master password.</summary>
        public async Task<VaultOpenResult> UnlockAsync(string password)
        {
            if (string.IsNullOrEmpty(password))
                return VaultOpenResult.WrongPassword;

            await _transition.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!VaultExists)
                    return VaultOpenResult.NoVault;
                if (_current is not null)
                    return VaultOpenResult.Opened;
                return await OpenAsync(vault => vault.LoadCredentialsAsync(password)).ConfigureAwait(false);
            }
            finally
            {
                _transition.Release();
            }
        }

        /// <summary>Opens the vault with its vault key, kept by a quick unlock such as Face ID.</summary>
        public async Task<VaultOpenResult> UnlockWithKeyAsync(byte[] vaultKey)
        {
            ArgumentNullException.ThrowIfNull(vaultKey);
            await _transition.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!VaultExists)
                    return VaultOpenResult.NoVault;
                if (_current is not null)
                    return VaultOpenResult.Opened;
                return await OpenAsync(vault => vault.LoadCredentialsAsync(vaultKey)).ConfigureAwait(false);
            }
            finally
            {
                _transition.Release();
            }
        }

        /// <summary>
        /// Takes the vault file at <paramref name="sourcePath"/> as this device's vault, if <paramref name="password"/> opens
        /// it, and opens it. Nothing of the file is kept when the password is wrong or the file is not a vault.
        /// </summary>
        public async Task<VaultOpenResult> ImportAsync(string sourcePath, string password)
        {
            ArgumentNullException.ThrowIfNull(sourcePath);
            if (string.IsNullOrEmpty(password))
                return VaultOpenResult.WrongPassword;

            await _transition.WaitAsync().ConfigureAwait(false);
            try
            {
                if (VaultExists)
                    return VaultOpenResult.VaultExists;

                var check = await Task.Run(() => CheckImport(sourcePath, password)).ConfigureAwait(false);
                if (check != VaultOpenResult.Opened)
                    return check;

                var directory = Path.GetDirectoryName(_vaultPath);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                var staging = _vaultPath + ".import";
                try
                {
                    File.Copy(sourcePath, staging, overwrite: true);
                    File.Move(staging, _vaultPath, overwrite: false);
                }
                finally
                {
                    TryDelete(staging);
                }

                var result = await OpenAsync(vault => vault.LoadCredentialsAsync(password)).ConfigureAwait(false);
                if (result != VaultOpenResult.Opened)
                {
                    // Checked above, so this is an I/O failure: do not leave a vault behind that the user did not get into.
                    _logger.LogError("The imported vault did not open after it was copied: {Result}", result);
                    TryDelete(_vaultPath);
                }
                return result;
            }
            finally
            {
                _transition.Release();
            }
        }

        /// <summary>
        /// Creates an entry (<see cref="EntryPatch.Id"/> null) or changes a stored one, applying only the fields the patch
        /// has: a stored entry keeps what the patch leaves out. Sets the modification time, the creation time of a new
        /// entry, and the password history through the vault.
        /// </summary>
        /// <returns>The id of the saved entry.</returns>
        /// <exception cref="EntryPatchException">The patch cannot be saved (no name, a wrong port, another type).</exception>
        /// <exception cref="KeyNotFoundException">The entry or the group does not exist, or the entry is in the trash.</exception>
        public async Task<Guid> SaveEntryAsync(EntryPatch patch)
        {
            ArgumentNullException.ThrowIfNull(patch);
            var vault = Vault;
            Guid? groupId = patch.GroupId is { } group ? (group == Guid.Empty ? null : group) : null;
            if (groupId is { } id && !vault.PasswordGroups.Any(g => g.Id == id))
                throw new KeyNotFoundException("The group does not exist.");

            var now = DateTime.UtcNow;
            if (patch.Id is not { } entryId)
            {
                var created = Credential.CreateNew(patch.Kind ?? throw new EntryPatchException("A new entry needs a type."));
                EntryPatches.Apply(created, patch);
                created.CreationTime = created.LastModifiedTime = now;
                await vault.AddCredential(created, groupId).ConfigureAwait(false);
                return created.Id;
            }

            var stored = vault.Credentials.FirstOrDefault(c => c.Id == entryId)
                ?? throw new KeyNotFoundException("The entry does not exist or is in the trash.");
            if (patch.Kind is { } kind && kind != stored.Type)
                throw new EntryPatchException("The type of an entry cannot be changed.");

            var edited = stored.Clone();
            EntryPatches.Apply(edited, patch);
            edited.LastModifiedTime = now;
            await vault.EditCredential(edited, groupId, changeGroup: patch.GroupId.HasValue).ConfigureAwait(false);
            return entryId;
        }

        // ---- Groups ----

        /// <summary>Creates a group (<paramref name="id"/> null) or renames one; a null icon keeps the stored icon.</summary>
        /// <returns>The saved group.</returns>
        /// <exception cref="EntryPatchException">The name is empty.</exception>
        /// <exception cref="KeyNotFoundException">The group to rename does not exist.</exception>
        public async Task<PasswordGroup> SaveGroupAsync(Guid? id, string name, string icon = null)
        {
            var vault = Vault;
            if (string.IsNullOrWhiteSpace(name))
                throw new EntryPatchException("The group needs a name.");

            PasswordGroup group;
            if (id is { } groupId)
            {
                var stored = vault.PasswordGroups.FirstOrDefault(g => g.Id == groupId)
                    ?? throw new KeyNotFoundException("The group does not exist.");
                group = stored with { Name = name.Trim(), Icon = icon ?? stored.Icon };
            }
            else
            {
                group = new PasswordGroup(Guid.NewGuid(), name.Trim(), icon ?? DefaultGroupIcon);
            }

            await vault.SaveGroup(group, isNew: id is null).ConfigureAwait(false);
            return group;
        }

        /// <summary>The folder glyph the Windows app gives a new group.</summary>
        public const string DefaultGroupIcon = "";

        /// <summary>Deletes a group; its entries stay, without a group.</summary>
        /// <exception cref="KeyNotFoundException">The group does not exist.</exception>
        public async Task DeleteGroupAsync(Guid id)
        {
            var vault = Vault;
            if (!vault.PasswordGroups.Any(g => g.Id == id))
                throw new KeyNotFoundException("The group does not exist.");
            await vault.DeleteGroup(id).ConfigureAwait(false);
        }

        /// <summary>Puts entries into a group; null or <see cref="Guid.Empty"/> takes them out of their groups.</summary>
        /// <exception cref="KeyNotFoundException">The group does not exist.</exception>
        public async Task MoveEntriesAsync(IReadOnlyCollection<Guid> ids, Guid? groupId)
        {
            ArgumentNullException.ThrowIfNull(ids);
            var vault = Vault;
            Guid? target = groupId == Guid.Empty ? null : groupId;
            if (target is { } id && !vault.PasswordGroups.Any(g => g.Id == id))
                throw new KeyNotFoundException("The group does not exist.");
            var visible = vault.Credentials.Select(c => c.Id).ToHashSet();
            await vault.MoveCredentials(ids.Where(visible.Contains).ToList(), target).ConfigureAwait(false);
        }

        // ---- Trash ----

        /// <summary>How long an entry stays in the trash before it is deleted for good.</summary>
        public static TimeSpan TrashRetention => PasswordVault.TrashRetention;

        /// <summary>Moves an entry to the trash; it keeps its data and group.</summary>
        /// <exception cref="KeyNotFoundException">The entry does not exist or is already in the trash.</exception>
        public async Task TrashEntryAsync(Guid id)
        {
            var vault = Vault;
            var entry = vault.Credentials.FirstOrDefault(c => c.Id == id)
                ?? throw new KeyNotFoundException("The entry does not exist or is in the trash.");
            await vault.MoveToTrash(entry).ConfigureAwait(false);
        }

        /// <summary>Entries in the trash, most recently deleted first, after deleting the expired ones.</summary>
        public async Task<IReadOnlyList<TrashEntry>> ListTrashAsync()
        {
            var vault = Vault;
            await vault.PurgeExpiredTrash().ConfigureAwait(false);
            return vault.TrashedCredentials.Select(item => new TrashEntry(item.Credential, item.DeletedAt, item.PurgeAt)).ToList();
        }

        /// <summary>Brings entries back from the trash, into their group if it still exists.</summary>
        public Task RestoreEntriesAsync(IReadOnlyCollection<Guid> ids)
        {
            ArgumentNullException.ThrowIfNull(ids);
            return Vault.RestoreFromTrash(ids);
        }

        /// <summary>Deletes entries for good; only entries in the trash are deleted, other ids are ignored.</summary>
        public Task PurgeEntriesAsync(IReadOnlyCollection<Guid> ids)
        {
            ArgumentNullException.ThrowIfNull(ids);
            var vault = Vault;
            var trashed = vault.TrashedCredentials.Select(item => item.Credential.Id).ToHashSet();
            return vault.DeleteCredentials(ids.Where(trashed.Contains).ToList());
        }

        /// <summary>Deletes the entries whose time in the trash is over, as the Windows app does after unlock.</summary>
        public Task PurgeExpiredTrashAsync() => Vault.PurgeExpiredTrash();

        /// <summary>
        /// Locks the vault: cancels the transfers of the current sync, zeroes the key and drops the decrypted vault.
        /// Safe to call while another command runs and when already locked.
        /// </summary>
        public async Task LockAsync()
        {
            // Cancel first and outside the gate: a sync holds no gate, and an unlock in progress is let finish and then locked.
            var current = _current;
            current?.Sync.CancelTransfers();

            await _transition.WaitAsync().ConfigureAwait(false);
            try
            {
                current = _current;
                if (current is null)
                    return;
                _current = null;
                current.Sync.CancelTransfers();
                try
                {
                    await current.Vault.LockAsync().ConfigureAwait(false);
                }
                finally
                {
                    current.Dispose();
                }
            }
            finally
            {
                _transition.Release();
            }
            StateChanged?.Invoke();
        }

        public async ValueTask DisposeAsync()
        {
            await LockAsync().ConfigureAwait(false);
            _transition.Dispose();
        }

        private static bool IsLongEnough(string password) =>
            !string.IsNullOrWhiteSpace(password) && password.Length >= MinimumPasswordLength;

        private async Task<VaultOpenResult> OpenAsync(Func<CredentialsCryptoService, Task<CredentialLoadResult>> load)
        {
            var scope = _scopes.CreateAsyncScope();
            var unlock = new Unlock(scope);
            try
            {
                var result = await load(unlock.Vault).ConfigureAwait(false);
                if (result != CredentialLoadResult.Loaded)
                {
                    await unlock.Vault.ClearAsync().ConfigureAwait(false);
                    unlock.Dispose();
                    return result switch
                    {
                        CredentialLoadResult.NewerVersion => VaultOpenResult.NewerVersion,
                        CredentialLoadResult.WrongKey => VaultOpenResult.WrongKey,
                        _ => VaultOpenResult.WrongPassword,
                    };
                }
            }
            catch
            {
                unlock.Dispose();
                throw;
            }

            _current = unlock;
            StateChanged?.Invoke();
            return VaultOpenResult.Opened;
        }

        private VaultOpenResult CheckImport(string sourcePath, string password)
        {
            try
            {
                var info = new FileInfo(sourcePath);
                if (!info.Exists || info.Length == 0 || info.Length > MaxImportSize)
                    return VaultOpenResult.WrongPassword;

                using var scope = _scopes.CreateScope();
                var crypto = scope.ServiceProvider.GetRequiredService<CryptoService>();
                using var stream = File.OpenRead(sourcePath);
                CredentialsCryptoService.ReadVault(crypto, stream, password, out var key);
                key?.Dispose();
                return VaultOpenResult.Opened;
            }
            catch (UnsupportedVaultVersionException)
            {
                return VaultOpenResult.NewerVersion;
            }
            catch (Exception ex)
            {
                // A wrong password and a file that is not a vault look the same to the user.
                _logger.LogWarning(ex, "The picked file did not open as a vault");
                return VaultOpenResult.WrongPassword;
            }
        }

        private void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Could not delete {Path}", path);
            }
        }

        private sealed class Unlock(AsyncServiceScope scope) : IDisposable
        {
            public AsyncServiceScope Scope { get; } = scope;
            public CredentialsCryptoService Vault { get; } = scope.ServiceProvider.GetRequiredService<CredentialsCryptoService>();
            public SyncService Sync { get; } = scope.ServiceProvider.GetRequiredService<SyncService>();

            // Disposes the scoped services of this unlock, the sync among them.
            public void Dispose() => Scope.Dispose();
        }
    }
}
