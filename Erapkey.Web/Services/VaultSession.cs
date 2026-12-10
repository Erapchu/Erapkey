using Erapkey.Core.Clouds.Services;
using Erapkey.Core.Helpers;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Microsoft.AspNetCore.Components;
using System.Net;
using System.Security.Cryptography;

namespace Erapkey.Web.Services;

public enum VaultState
{
    Loading,
    /// <summary>The build has no Yandex OAuth client id.</summary>
    NotConfigured,
    /// <summary>No Yandex session and no saved copy of the vault.</summary>
    SignedOut,
    /// <summary>Signed in, but there is no vault yet: none in the cloud, or it was not downloaded.</summary>
    NoVault,
    Locked,
    Unlocked
}

/// <summary>
/// The vault of this page: the encrypted copy from Yandex Disk, kept in IndexedDB for offline use, and while
/// unlocked its contents and key in memory only. Read-only: the web client never writes the vault.
/// </summary>
public sealed class VaultSession : IDisposable
{
    private const string FileKey = "vault";
    private const string RevisionKey = "vault.revision";
    private const string SavedAtKey = "vault.savedAt";
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(5);

    private readonly CryptoService _crypto;
    private readonly YandexDiskCloudService _cloud;
    private readonly WebTokenHolder _tokens;
    private readonly YandexSignIn _signIn;
    private readonly BrowserStorage _storage;
    private readonly NavigationManager _navigation;
    private readonly CancellationTokenSource _lifetime = new();
    private byte[]? _file;
    private VaultKey? _key;
    private bool _initialized;

    public VaultSession(CryptoService crypto, YandexDiskCloudService cloud, WebTokenHolder tokens, YandexSignIn signIn,
        BrowserStorage storage, NavigationManager navigation)
    {
        _crypto = crypto;
        _cloud = cloud;
        _tokens = tokens;
        _signIn = signIn;
        _storage = storage;
        _navigation = navigation;
    }

    /// <summary>Raised after any change of the properties below.</summary>
    public event Action? Changed;

    public VaultState State { get; private set; } = VaultState.Loading;
    public bool IsSignedIn => _tokens.HasSession;
    public bool CanSignIn => _signIn.IsConfigured;
    public bool IsRefreshing { get; private set; }

    /// <summary>When the saved copy was downloaded; null without one.</summary>
    public DateTimeOffset? SavedAt { get; private set; }

    /// <summary>A problem or notice to show, cleared by the next action.</summary>
    public string? Message { get; private set; }

    public IReadOnlyList<VaultEntry> Entries { get; private set; } = [];
    public IReadOnlyList<PasswordGroup> Groups { get; private set; } = [];

    public async Task InitializeAsync()
    {
        if (_initialized)
            return;
        _initialized = true;

        _file = await _storage.ReadFileAsync(FileKey);
        SavedAt = DateTimeOffset.TryParse(_storage.Get(SavedAtKey), out var savedAt) ? savedAt : null;
        if (!_signIn.IsConfigured)
        {
            // A saved copy still opens without Yandex (for example one chosen on the benchmark page).
            SetState(_file is not null ? VaultState.Locked : VaultState.NotConfigured);
            return;
        }

        try
        {
            await _signIn.TryCompleteAsync(_lifetime.Token);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            Message = ex.Message;
        }

        SetState(_file is not null ? VaultState.Locked : IsSignedIn ? VaultState.NoVault : VaultState.SignedOut);

        _ = LockWhenIdleAsync(_lifetime.Token);
        if (IsSignedIn)
            await RefreshAsync();
    }

    public void SignIn() => _signIn.Start();

    /// <summary>Downloads the vault from Yandex Disk when it differs from the saved copy.</summary>
    public async Task RefreshAsync()
    {
        if (IsRefreshing || !IsSignedIn)
            return;

        IsRefreshing = true;
        Message = null;
        Changed?.Invoke();
        try
        {
            var revision = await _cloud.GetRevision(Constants.PasswordsFileName, _lifetime.Token);
            if (revision is null)
            {
                if (_file is null)
                    Message = "На Яндекс.Диске ещё нет хранилища. Синхронизируйте его с Яндекс.Диском в Erapkey на компьютере.";
                return;
            }

            if (_file is not null && revision == _storage.Get(RevisionKey))
                return;

            // The revision is taken before the download: if the file changes in between, the next check downloads again.
            var file = await _cloud.Download(Constants.PasswordsFileName, _lifetime.Token);
            if (file is null)
                return;

            await _storage.WriteFileAsync(FileKey, file);
            _storage.Set(RevisionKey, revision);
            SavedAt = DateTimeOffset.Now;
            _storage.Set(SavedAtKey, SavedAt.Value.ToString("O"));
            _file = file;

            if (State == VaultState.Unlocked)
                ReopenWithKey();
            else
                SetState(VaultState.Locked);
        }
        catch (Exception ex) when (ex is InvalidOperationException
            || ex is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
        {
            // The refresh token was revoked or expired: Yandex needs a new sign-in. The saved copy still opens.
            await _tokens.RemoveToken();
            Message = "Сеанс Яндекса истёк. Войдите снова, чтобы обновить хранилище.";
            if (_file is null)
                SetState(VaultState.SignedOut);
        }
        catch (HttpRequestException)
        {
            Message = _file is null
                ? "Не удалось связаться с Яндекс.Диском."
                : "Нет связи с Яндекс.Диском: открыта сохранённая копия.";
        }
        catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
        {
            Message = "Яндекс.Диск не ответил вовремя.";
        }
        finally
        {
            IsRefreshing = false;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Saves a vault file chosen in the browser as the copy to open, for testing without Yandex. The next refresh
    /// from Yandex Disk replaces it.
    /// </summary>
    public async Task UseLocalCopyAsync(byte[] file)
    {
        await InitializeAsync();
        Lock();
        await _storage.WriteFileAsync(FileKey, file);
        _storage.Remove(RevisionKey);
        SavedAt = DateTimeOffset.Now;
        _storage.Set(SavedAtKey, SavedAt.Value.ToString("O"));
        _file = file;
        Message = null;
        SetState(VaultState.Locked);
    }

    /// <summary>Opens the saved copy with the master password: false for a wrong password.</summary>
    public async Task<bool> UnlockAsync(string password)
    {
        if (_file is null)
            return false;

        Message = null;
        // Argon2 runs on the only thread of the page: let the page show the progress first.
        await Task.Delay(30);
        try
        {
            using var stream = new MemoryStream(_file, writable: false);
            if (CryptoService.ReadFormat(stream) == 0)
            {
                Message = "Хранилище в старом формате, веб-версия его не открывает. Откройте и сохраните его в Erapkey на компьютере.";
                Changed?.Invoke();
                return false;
            }

            var vault = _crypto.DecryptFromStream<PasswordVault>(stream, password, out var key);
            Show(vault, key);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (UnsupportedVaultVersionException)
        {
            Message = "Хранилище записано более новой версией Erapkey, чем эта страница. Обновите страницу позже.";
        }
        catch (InvalidDataException)
        {
            Message = "Сохранённая копия хранилища повреждена. Обновите её с Яндекс.Диска.";
        }

        Changed?.Invoke();
        return false;
    }

    public void Lock()
    {
        if (State != VaultState.Unlocked)
            return;

        _key?.Dispose();
        _key = null;
        Entries = [];
        Groups = [];
        SetState(VaultState.Locked);
    }

    /// <summary>
    /// Removes everything Erapkey Web keeps in this browser and reloads the page. The Yandex session is revoked
    /// when Yandex allows it; otherwise it stays in the Yandex ID sessions list until it expires.
    /// </summary>
    public async Task ForgetDeviceAsync()
    {
        Lock();
        var token = _tokens.OAuthInfo;
        if (!string.IsNullOrEmpty(token.AccessToken))
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await _cloud.OAuthProvider.RevokeTokenAsync(token, timeout.Token);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
            }
        }

        await _tokens.RemoveToken();
        await _storage.ForgetDeviceAsync();
        _navigation.NavigateTo(_navigation.BaseUri, forceLoad: true);
    }

    /// <summary>A new copy arrived while unlocked: opens it with the key in memory, or locks when the key changed.</summary>
    private void ReopenWithKey()
    {
        using var stream = new MemoryStream(_file!, writable: false);
        try
        {
            if (_key is not null && _crypto.TryDecryptWithKey<PasswordVault>(stream, _key.Key, out var vault, out var fileKey))
            {
                Show(vault, fileKey);
                return;
            }
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException or UnsupportedVaultVersionException)
        {
        }

        Lock();
        Message = "Хранилище изменилось на другом устройстве (например, сменился мастер-пароль). Введите пароль снова.";
    }

    private void Show(PasswordVault vault, VaultKey key)
    {
        _key?.Dispose();
        _key = key;

        var groups = vault.Groups.Values.Where(change => !change.IsDeleted).Select(change => change.Group)
            .ToDictionary(group => group.Id);
        Groups = groups.Values.OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        var entries = vault.Credentials
            .Where(credential => !(vault.Trash.TryGetValue(credential.Id, out var trash) && trash.IsTrashed))
            .Select(credential => new VaultEntry(credential,
                vault.Assignments.TryGetValue(credential.Id, out var assignment) && assignment.GroupId is { } groupId
                    ? groups.GetValueOrDefault(groupId)
                    : null));
        Entries = EntryOrdering.Sort(entries, Core.Settings.SortType.Name, Core.Settings.OrderType.Ascending,
            entry => entry.Name, entry => entry.Credential.CreationTime, entry => entry.Credential.LastModifiedTime);
        SetState(VaultState.Unlocked);
    }

    private async Task LockWhenIdleAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                if (State == VaultState.Unlocked && _storage.IdleSeconds() >= IdleTimeout.TotalSeconds)
                {
                    Lock();
                    Message = "Хранилище заблокировано после 5 минут бездействия.";
                    Changed?.Invoke();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void SetState(VaultState state)
    {
        State = state;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        _key?.Dispose();
    }
}
