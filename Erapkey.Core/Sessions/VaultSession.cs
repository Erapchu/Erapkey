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
