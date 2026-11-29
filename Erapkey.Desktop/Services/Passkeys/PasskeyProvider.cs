using CommunityToolkit.Mvvm.ComponentModel;
using Erapkey.Core.Localization;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Erapkey.Core.Services.Passkeys;
using Erapkey.Desktop.Settings;
using Erapkey.Desktop.Views.Windows;
using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Erapkey.Desktop.Services.Passkeys;

public sealed class PasskeyProvider(AppSettingsService settings, ILogger<PasskeyProvider> logger) : ObservableObject
{
    private readonly SemaphoreSlim _registration = new(1);
    private readonly object _operationGate = new();
    private readonly object _cacheWriteGate = new();
    private readonly App _app = (App)Application.Current;
    private PasskeyComServer _server;
    private CredentialsCryptoService _vault;
    private volatile byte[] _signingKey;
    private volatile bool _isUnlocked;
    private CancellationTokenSource _activeOperation;
    private Guid _transaction;
    private string _statusKey;
    private int? _statusError;
    private volatile bool _stopping;
    private int _cacheQueued;
    private PasskeyData[] _lastCache;

    public bool IsSupported { get; } = WindowsPasskeyApi.IsSupported;
    public bool HasIdentity { get; } = WindowsPasskeyApi.HasIdentity;
    public string Status
    {
        get
        {
            var value = LocalizationManager.Instance[_statusKey ?? (HasIdentity ? "PasskeyProviderOff" : "PasskeyProviderNeedsIdentity")];
            return _statusError.HasValue ? $"{value} (0x{_statusError:X8})" : value;
        }
    }
    internal bool IsUnlocked => _isUnlocked;

    internal async Task RestoreRegistrationAsync()
    {
        if (settings.Settings.PasskeyProviderEnabled && HasIdentity && IsSupported)
            await SetRegistrationAsync(true);
    }

    internal async Task<bool> SetRegistrationAsync(bool enabled)
    {
        await _registration.WaitAsync();
        try
        {
            if (_stopping || !HasIdentity || !IsSupported)
                return false;

            if (enabled)
            {
                var hr = await Task.Run(() => WindowsPasskeyApi.GetState(out _));
                if (_stopping)
                    return false;

                if (hr == WindowsPasskeyApi.NotFound)
                {
                    await StartServerAsync();
                    if (_stopping)
                        return false;
                    _signingKey = await Task.Run(RegisterAndReadSigningKey);
                }
                else
                {
                    WindowsPasskeyApi.Check(hr);
                    // On COM activation Windows can call the class as soon as it is registered.
                    _signingKey = await Task.Run(WindowsPasskeyApi.ReadSigningKey);
                    if (!_stopping)
                        await StartServerAsync();
                }
                if (_stopping)
                {
                    _signingKey = null;
                    return false;
                }
                LogKey("request signing", _signingKey);
                await Task.Run(() =>
                {
                    try { LogKey("Hello verification", WindowsPasskeyApi.ReadUserVerificationKey()); }
                    catch (Exception error) { logger.LogWarning(error, "Could not read the Windows Hello verification key"); }
                });
                await RefreshStatusCoreAsync();
                QueueCacheRefresh();
            }
            else
            {
                var signingKey = _signingKey;
                _signingKey = null;
                CancelOperation();
                try { await Task.Run(WindowsPasskeyApi.Unregister); }
                catch
                {
                    if (!_stopping)
                        _signingKey = signingKey;
                    throw;
                }
                await StopServerAsync();
                _lastCache = null;
                SetStatus("PasskeyProviderOff");
            }
            return true;
        }
        catch (Exception error)
        {
            if (enabled)
            {
                _signingKey = null;
                await StopServerAsync();
            }
            logger.LogError(error, "Windows passkey provider configuration failed");
            SetStatus("PasskeyProviderError", error.HResult);
            return false;
        }
        finally { _registration.Release(); }
    }

    private byte[] RegisterAndReadSigningKey()
    {
        WindowsPasskeyApi.Register();
        try { return WindowsPasskeyApi.ReadSigningKey(); }
        catch
        {
            try { WindowsPasskeyApi.Unregister(); }
            catch (Exception error) { logger.LogWarning(error, "Could not undo Windows passkey registration"); }
            throw;
        }
    }

    private Task StartServerAsync() => (_server ??= new PasskeyComServer(this)).Started;

    internal async Task RefreshStatusAsync()
    {
        if (_signingKey == null || _stopping)
            return;
        await _registration.WaitAsync();
        try
        {
            if (!_stopping && _signingKey != null)
                await RefreshStatusCoreAsync();
        }
        finally { _registration.Release(); }
    }

    private async Task RefreshStatusCoreAsync()
    {
        try
        {
            var state = await Task.Run(() =>
            {
                WindowsPasskeyApi.Check(WindowsPasskeyApi.GetState(out var value));
                return value;
            });
            SetStatus(state == 1 ? "PasskeyProviderOn" : "PasskeyProviderEnableInWindows");
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "Could not read Windows passkey provider status");
            SetStatus("PasskeyProviderError", error.HResult);
        }
    }

    private void SetStatus(string key, int? error = null)
    {
        if (_statusKey == key && _statusError == error)
            return;
        _statusKey = key;
        _statusError = error;
        RefreshLocalization();
    }

    internal void RefreshLocalization() => OnPropertyChanged(nameof(Status));

    internal void OpenWindowsSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:passkeys-advancedoptions") { UseShellExecute = true }); }
        catch (Exception error)
        {
            logger.LogWarning(error, "Could not open Windows passkey settings");
            SetStatus("PasskeyProviderError", error.HResult);
        }
    }

    internal void SetVault(CredentialsCryptoService vault)
    {
        if (_vault != null)
            _vault.VaultChanged -= QueueCacheRefresh;
        _vault = vault;
        if (_vault != null)
            _vault.VaultChanged += QueueCacheRefresh;
        _isUnlocked = vault != null;
        if (!_isUnlocked)
            CancelOperation(unlessWaitingForUnlock: true);
        QueueCacheRefresh();
    }

    internal void QueueCacheRefresh()
    {
        if (_signingKey != null && !_app.Dispatcher.HasShutdownStarted && Interlocked.Exchange(ref _cacheQueued, 1) == 0)
            _app.Dispatcher.BeginInvoke(new Action(async () => await RefreshCacheAsync()));
    }

    private async Task RefreshCacheAsync()
    {
        Interlocked.Exchange(ref _cacheQueued, 0);
        await _registration.WaitAsync();
        try
        {
            if (_signingKey == null || _stopping || (_vault == null && settings.Settings.ShowPasskeysWhileLocked))
                return;

            var passkeys = (_vault?.Credentials.SelectMany(entry => entry.Login?.Passkeys ?? []) ?? [])
                .Where(passkey => passkey.IsLive && passkey.CredentialId is { Length: > 0 } &&
                    passkey.UserHandle is { Length: > 0 } && !string.IsNullOrEmpty(passkey.RpId))
                .GroupBy(passkey => Convert.ToHexString(passkey.CredentialId), StringComparer.Ordinal)
                .Select(group => group.OrderByDescending(passkey => passkey.ModifiedAt).First() with { PrivateKey = null })
                .OrderBy(passkey => Convert.ToHexString(passkey.CredentialId), StringComparer.Ordinal)
                .ToArray();
            if (_lastCache != null && _lastCache.SequenceEqual(passkeys))
                return;

            _lastCache = null;
            await Task.Run(() =>
            {
                lock (_cacheWriteGate)
                    if (!_stopping)
                        WindowsPasskeyApi.ReplaceCache(passkeys);
            });
            _lastCache = passkeys;
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "Could not refresh Windows passkey metadata");
        }
        finally { _registration.Release(); }
    }

    internal void Stop()
    {
        _stopping = true;
        var registered = _signingKey != null;
        _signingKey = null;
        SetVault(null);
        CancelOperation();
        if (registered && !settings.Settings.ShowPasskeysWhileLocked)
        {
            try
            {
                lock (_cacheWriteGate)
                    WindowsPasskeyApi.ReplaceCache([]);
            }
            catch (Exception error)
            {
                logger.LogWarning(error, "Could not clear Windows passkey metadata on exit");
            }
        }
        _ = StopServerAsync();
    }

    private Task StopServerAsync()
    {
        var server = _server;
        _server = null;
        return server?.StopAsync() ?? Task.CompletedTask;
    }

    private bool _waitingForUnlock;

    internal int Perform(PluginRequest request, bool create, out PluginResponse response)
    {
        response = default;
        try
        {
            var signingKey = _signingKey;
            if (signingKey == null)
                return WindowsPasskeyApi.AccessDenied;
            if (request.Type != 1 || request.Encoded == 0 || request.EncodedLength is 0 or > 1024 * 1024 ||
                request.Signature == 0 || request.SignatureLength is 0 or > 1024)
                return WindowsPasskeyApi.InvalidArgument;

            var encoded = WindowsPasskeyApi.Bytes(request.Encoded, request.EncodedLength);
            var signature = WindowsPasskeyApi.Bytes(request.Signature, request.SignatureLength);
            if (!WindowsPasskeyApi.VerifySignature(signingKey, encoded, signature))
            {
                logger.LogWarning("Rejected a Windows passkey request with an invalid signature");
                return WindowsPasskeyApi.AccessDenied;
            }

            var make = create ? WindowsPasskeyApi.DecodeMake(encoded) : null;
            var get = create ? null : WindowsPasskeyApi.DecodeGet(encoded);
            if (make is { SupportsEs256: false })
                return WindowsPasskeyApi.NotSupported;

            using var operation = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            lock (_operationGate)
            {
                if (_signingKey != signingKey)
                    return WindowsPasskeyApi.AccessDenied;
                if (_activeOperation != null)
                    return WindowsPasskeyApi.Busy;
                _activeOperation = operation;
                _transaction = request.TransactionId;
            }
            try
            {
                var task = _app.Dispatcher.InvokeAsync(() => RunAsync(request, encoded, make, get, operation.Token),
                    System.Windows.Threading.DispatcherPriority.Normal, operation.Token).Task.Unwrap();
                var result = task.GetAwaiter().GetResult();
                response.Encoded = WindowsPasskeyApi.CopyForCom(result);
                response.EncodedLength = (uint)result.Length;
                return 0;
            }
            finally
            {
                lock (_operationGate)
                    _activeOperation = null;
            }
        }
        catch (OperationCanceledException) { return WindowsPasskeyApi.Cancelled; }
        catch (PasskeyExcludedException) { return WindowsPasskeyApi.AlreadyExists; }
        catch (CryptographicException error)
        {
            logger.LogWarning(error, "Windows passkey cryptographic verification failed");
            return WindowsPasskeyApi.AccessDenied;
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "Windows passkey operation failed");
            return error.HResult;
        }
    }

    internal int Cancel(PluginCancelRequest request)
    {
        try
        {
            var key = _signingKey;
            if (key == null)
                return WindowsPasskeyApi.AccessDenied;
            // No document says what Windows signs here, and Microsoft's sample does not check it. A cancellation can
            // only end the prompt of a transaction whose ID the caller knows, so a mismatch is only logged.
            if (!IsCancellationSigned(key, request))
                logger.LogWarning("A Windows passkey cancellation did not carry a signature over its transaction ID");
            lock (_operationGate)
            {
                if (_transaction != request.TransactionId || _activeOperation == null)
                    return WindowsPasskeyApi.NotFound;
                _activeOperation.Cancel();
                return 0;
            }
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "Windows passkey cancellation failed");
            return error.HResult;
        }
    }

    private static bool IsCancellationSigned(byte[] key, PluginCancelRequest request)
    {
        if (request.Signature == 0 || request.SignatureLength is 0 or > 1024)
            return false;
        try
        {
            return WindowsPasskeyApi.VerifySignature(key, request.TransactionId.ToByteArray(),
                WindowsPasskeyApi.Bytes(request.Signature, request.SignatureLength));
        }
        catch (CryptographicException) { return false; }
    }

    private void CancelOperation(bool unlessWaitingForUnlock = false)
    {
        lock (_operationGate)
            if (!unlessWaitingForUnlock || !_waitingForUnlock)
                _activeOperation?.Cancel();
    }

    private async Task<byte[]> RunAsync(PluginRequest operation, byte[] encoded, WindowsPasskeyApi.MakeRequest make,
        WindowsPasskeyApi.GetRequest get, CancellationToken cancellation)
    {
        var vault = await GetVaultAsync(operation.Window, cancellation);
        var rpId = make?.RpId ?? get.RpId;
        PasskeyMatch[] choices = make != null ? [] : PasskeyLookup.Find(vault.Credentials, rpId, get.Allow).ToArray();
        if (get != null && choices.Length == 0)
            throw new COMException("No matching passkey.", WindowsPasskeyApi.NotFound);
        // Before Windows Hello: the user picked Erapkey in the Windows dialog, and asking for Hello only to refuse is pointless.
        // SavePasskey checks the list again, in case the vault changed while the prompt was open.
        if (make is { Exclude.Length: > 0 } && PasskeyLookup.Find(vault.Credentials, rpId, make.Exclude).Count > 0)
            throw new PasskeyExcludedException();

        var logins = make == null ? [] : vault.Credentials.Where(entry => entry.Login != null &&
            string.Equals(entry.Login.LoginField.Value, make.User.Name, StringComparison.Ordinal) &&
            Uri.TryCreate(entry.Login.SiteField.Value, UriKind.Absolute, out var site) &&
            (string.Equals(site.IdnHost, rpId, StringComparison.OrdinalIgnoreCase) ||
                site.IdnHost.EndsWith("." + rpId, StringComparison.OrdinalIgnoreCase))).ToArray();
        var dialog = new PasskeyConfirmWindow(operation.Window, rpId, make?.User.Name, make != null, choices, logins,
            async (window, user) => await Task.Run(() =>
                WindowsPasskeyApi.VerifyUser(window, operation.TransactionId, user, rpId, encoded), cancellation));
        using (cancellation.Register(() => dialog.Dispatcher.BeginInvoke(new Action(dialog.Cancel))))
        {
            cancellation.ThrowIfCancellationRequested();
            if (dialog.ShowDialog() != true)
                throw dialog.VerificationError ?? new OperationCanceledException();
        }

        cancellation.ThrowIfCancellationRequested();
        if (_vault != vault || vault.IsLocked)
            throw new OperationCanceledException();

        if (make != null)
        {
            var created = PasskeyAuthenticator.Create(rpId, make.RpName, make.User, userVerified: true, DateTimeOffset.UtcNow);
            byte[] reply;
            try
            {
                reply = WindowsPasskeyApi.EncodeMakeResponse(created.AuthenticatorData);
                await vault.SavePasskey(created.Passkey, dialog.SelectedLogin, make.Exclude);
            }
            catch
            {
                CryptographicOperations.ZeroMemory(created.Passkey.PrivateKey);
                throw;
            }
            await RefreshCacheAsync();
            try { await _app.ReloadAfterPasskeyChangeAsync(vault); }
            catch (Exception error) { logger.LogWarning(error, "Could not reload logins after saving a passkey"); }
            return reply;
        }

        var selection = dialog.SelectedPasskey;
        var selected = PasskeyLookup.Find(vault.Credentials, rpId, [selection.Passkey.CredentialId]).FirstOrDefault();
        if (selected == null)
            throw new COMException("No matching passkey.", WindowsPasskeyApi.NotFound);
        return WindowsPasskeyApi.EncodeGetResponse(PasskeyAuthenticator.Sign(selected.Passkey, get.ClientDataHash, userVerified: true));
    }

    private async Task<CredentialsCryptoService> GetVaultAsync(nint owner, CancellationToken cancellation)
    {
        if (_vault != null)
            return _vault;

        _waitingForUnlock = true;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(1));
        try
        {
            var prompt = _app.Dispatcher.InvokeAsync(() => _app.ShowPasskeyUnlock(owner, timeout.Token),
                System.Windows.Threading.DispatcherPriority.Normal, timeout.Token);
            while (_vault == null && (!prompt.Task.IsCompleted || _app.IsUnlockPromptOpen))
                await Task.Delay(100, timeout.Token);
            await prompt.Task;
            if (_vault == null)
                throw new OperationCanceledException();
            return _vault;
        }
        finally { _waitingForUnlock = false; }
    }

    private void LogKey(string name, byte[] keyBlob)
    {
        try { logger.LogInformation("Windows passkey {Name} key: {Key}", name, WindowsPasskeyApi.DescribeKey(keyBlob)); }
        catch (Exception error) { logger.LogWarning(error, "Could not read the Windows passkey {Name} key", name); }
    }
}
