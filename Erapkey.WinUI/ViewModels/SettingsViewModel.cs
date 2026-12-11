using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Erapkey.Core.Authorization.Brokers;
using Erapkey.Core.Clouds.Enums;
using Erapkey.Core.Clouds.Services;
using Erapkey.Core.Helpers;
using Erapkey.Core.Localization;
using Erapkey.Core.Services;
using Erapkey.Core.Services.Browser;
using Erapkey.Core.Settings;
using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.Services;
using Erapkey.WinUI.Views.Dialogs;
using Erapkey.Windows.Browser;
using Erapkey.Windows.Updates;
using Erapkey.Windows.WindowsHello;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Media;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;

namespace Erapkey.WinUI.ViewModels;

/// <summary>A paired browser in the security settings.</summary>
public sealed class PairedBrowser(BrowserPairing pairing)
{
    public Guid Id { get; } = pairing.Id;

    public string Title { get; } = pairing.Browser is null or "?" ? pairing.Name : $"{pairing.Name} ({pairing.Browser})";

    public string LastUsed { get; } = L.Format("BrowserLastUsed", pairing.LastUsedAt.LocalDateTime.ToString("dd-MM-yyyy, HH:mm"));
}

/// <summary>A vault backup in the security settings.</summary>
public sealed class BackupItem(VaultBackupInfo info)
{
    internal VaultBackupInfo Info { get; } = info;

    public DateTime CreatedAt { get; } = info.CreatedAt.LocalDateTime;

    public string CreatedText => CreatedAt.ToString("dd-MM-yyyy, HH:mm:ss", LocalizationManager.Instance.Culture);

    public string Reason { get; } = L.Get("BackupReason" + info.Reason);
}

/// <summary>A cloud on the cloud sync page.</summary>
public sealed partial class CloudAccount(CloudType type, string title, SettingsViewModel owner) : ObservableObject
{
    public CloudType Type { get; } = type;
    public string Title { get; } = title;
    public bool CanSignIn { get; init; } = true;
    internal bool ProfileLoaded { get; set; }
    internal bool SigningOut { get; set; }
    internal CancellationTokenSource? ProfileCancellation { get; set; }
    internal Task ProfileRequest { get; set; } = Task.CompletedTask;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedOut), nameof(State))]
    public partial bool IsConnected { get; set; }

    public bool IsSignedOut => !IsConnected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State))]
    public partial bool FetchingUserInfo { get; set; }

    [ObservableProperty]
    public partial bool Transferring { get; set; }

    /// <summary>Local time of the last successful sync on this device; null if unknown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State))]
    public partial DateTime? LastSyncTime { get; set; }

    /// <summary>Current sync stage, shown under the progress bar.</summary>
    [ObservableProperty]
    public partial string? SyncState { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProfileImage))]
    public partial ImageSource? ProfileImage { get; set; }

    public bool HasProfileImage => ProfileImage is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State))]
    public partial string? UserName { get; set; }

    /// <summary>The line under the cloud's name: who is signed in and when it was last synced.</summary>
    public string State
    {
        get
        {
            if (!IsConnected)
                return CanSignIn ? "" : L.Get(Type + "OAuthNotConfigured");
            var user = UserName ?? "";
            if (LastSyncTime is not { } sync)
                return user;
            var last = L.Format("LastSyncFormatted", sync);
            return user.Length == 0 ? last : $"{user} · {last}";
        }
    }

    [RelayCommand]
    private Task SignIn() => owner.SignInAsync(this);

    [RelayCommand]
    private Task SignOut() => owner.SignOutAsync(this);

    [RelayCommand]
    private Task Sync() => owner.SyncAsync(this);
}

/// <summary>
/// Settings and its pages: appearance, language, security, cloud sync and about. One per unlock, like the shell.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly AppSettingsService _settings;
    private readonly CredentialsCryptoService _vault;
    private readonly SshAgentServer _sshAgent;
    private readonly WindowsHelloUnlock _windowsHello;
    private readonly BrowserPipeServer _browserServer;
    private readonly BrowserPairingStore _browserPairings;
    private readonly NativeMessagingRegistration _nativeMessaging;
    private readonly CloudServiceProvider _clouds;
    private readonly ImageDownloader _imageDownloader;
    private readonly SyncService _syncService;
    private readonly ILogger _logger;
    private readonly bool _loading;
    private bool _revertingWindowsHello;

    public SettingsViewModel(MainViewModel main, IServiceProvider services)
    {
        _main = main;
        _settings = services.GetRequiredService<AppSettingsService>();
        _vault = services.GetRequiredService<CredentialsCryptoService>();
        _sshAgent = services.GetRequiredService<SshAgentServer>();
        _windowsHello = services.GetRequiredService<WindowsHelloUnlock>();
        _browserServer = services.GetRequiredService<BrowserPipeServer>();
        _browserPairings = services.GetRequiredService<BrowserPairingStore>();
        _nativeMessaging = services.GetRequiredService<NativeMessagingRegistration>();
        _clouds = services.GetRequiredService<CloudServiceProvider>();
        _imageDownloader = services.GetRequiredService<ImageDownloader>();
        _syncService = services.GetRequiredService<SyncService>();
        _logger = services.GetRequiredService<ILoggerFactory>().CreateLogger<SettingsViewModel>();
        Updates = services.GetRequiredService<UpdateService>();

        // Loading the stored values must not save them, start or stop anything.
        _loading = true;
        var settings = _settings.Settings;
        Theme = settings.ThemeMode;
        AnimationsEnabled = settings.AnimationsEnabled;
        LanguageIndex = LocalizationManager.Normalize(settings.Language) switch { "en" => 1, "ru" => 2, _ => 0 };
        IdleLockTimeout = settings.IdleLockTimeout;
        LockOnWindowsLock = settings.LockOnWindowsLock;
        IsWindowsHelloAvailable = WindowsHelloUnlock.IsAvailable;
        WindowsHello = _windowsHello.IsEnabled;
        SshAgent = settings.SshAgentEnabled;
        BrowserExtension = settings.BrowserIntegrationEnabled;
        _loading = false;

        GoogleDrive = new CloudAccount(CloudType.GoogleDrive, "Google Drive", this)
        {
            CanSignIn = services.GetRequiredService<GoogleOAuthProvider>().IsConfigured
        };
        YandexDisk = new CloudAccount(CloudType.YandexDisk, L.Get("YandexDisk"), this)
        {
            CanSignIn = services.GetRequiredService<YandexOAuthProvider>().IsConfigured
        };
        foreach (var account in new[] { GoogleDrive, YandexDisk })
        {
            if (settings.LastSyncTimes.TryGetValue(account.Type, out var time))
                account.LastSyncTime = time.LocalDateTime;
        }

        _syncService.SyncStateChanged += SyncService_SyncStateChanged;
        Updates.PropertyChanged += Updates_PropertyChanged;
    }

    /// <summary>Stops listening to the services that outlive this view model, when the shell goes.</summary>
    public void Detach()
    {
        _syncService.SyncStateChanged -= SyncService_SyncStateChanged;
        Updates.PropertyChanged -= Updates_PropertyChanged;
    }

    private DialogService Dialogs => App.Current.Window.Dialogs;

    private Task ShowErrorAsync(string message) => Dialogs.MessageAsync(L.Get("Error"), message);

    #region Appearance and language

    [ObservableProperty]
    public partial AppTheme Theme { get; set; }

    public int ThemeIndex
    {
        get => (int)Theme;
        set => Theme = (AppTheme)Math.Max(0, value);
    }

    partial void OnThemeChanged(AppTheme value)
    {
        OnPropertyChanged(nameof(ThemeIndex));
        if (_loading)
            return;
        _settings.ThemeMode = value;
        _ = SaveAsync("SaveAppearanceSettingsFailed");
    }

    [ObservableProperty]
    public partial bool AnimationsEnabled { get; set; }

    partial void OnAnimationsEnabledChanged(bool value)
    {
        if (_loading)
            return;
        _settings.Settings.AnimationsEnabled = value;
        _ = SaveAsync("SaveAppearanceSettingsFailed");
    }

    /// <summary>0: system, 1: English, 2: Russian. The shell applies it by building the window again.</summary>
    [ObservableProperty]
    public partial int LanguageIndex { get; set; }

    public string Language => LanguageIndex switch { 1 => "en", 2 => "ru", _ => "system" };

    partial void OnLanguageIndexChanged(int value)
    {
        if (_loading)
            return;
        _settings.Language = Language;
        _ = SaveAsync("SaveAppearanceSettingsFailed");
    }

    #endregion

    #region Security

    [ObservableProperty]
    public partial IdleLockTimeout IdleLockTimeout { get; set; }

    private static readonly IdleLockTimeout[] IdleLockOptions =
    [
        IdleLockTimeout.Disabled, IdleLockTimeout.FiveMinutes, IdleLockTimeout.TenMinutes, IdleLockTimeout.FifteenMinutes,
        IdleLockTimeout.ThirtyMinutes, IdleLockTimeout.OneHour, IdleLockTimeout.TwoHours
    ];

    /// <summary>The position in the "lock after" list.</summary>
    public int IdleLockIndex
    {
        get => Math.Max(0, Array.IndexOf(IdleLockOptions, IdleLockTimeout));
        set => IdleLockTimeout = IdleLockOptions[Math.Clamp(value, 0, IdleLockOptions.Length - 1)];
    }

    partial void OnIdleLockTimeoutChanged(IdleLockTimeout value)
    {
        OnPropertyChanged(nameof(IdleLockIndex));
        SaveSecuritySettings();
    }

    [ObservableProperty]
    public partial bool LockOnWindowsLock { get; set; }

    partial void OnLockOnWindowsLockChanged(bool value) => SaveSecuritySettings();

    /// <summary>The user has set up Windows Hello (at least a PIN) on this computer.</summary>
    public bool IsWindowsHelloAvailable { get; }

    /// <summary>What unlock with Windows Hello does, or, when it is not set up, how to set it up.</summary>
    public string WindowsHelloDescription =>
        L.Get(IsWindowsHelloAvailable ? "WindowsHelloDescription" : "WindowsHelloUnavailable");

    /// <summary>Unlock with Windows Hello instead of the master password.</summary>
    [ObservableProperty]
    public partial bool WindowsHello { get; set; }

    partial void OnWindowsHelloChanged(bool value)
    {
        if (_loading || _revertingWindowsHello)
            return;
        _ = value ? EnableWindowsHelloAsync() : DisableWindowsHelloAsync();
    }

    private async Task DisableWindowsHelloAsync()
    {
        try
        {
            await _windowsHello.DisableAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to turn Windows Hello unlock off");
        }
    }

    private async Task EnableWindowsHelloAsync()
    {
        bool enabled;
        try
        {
            enabled = await _windowsHello.EnableAsync(_vault.CopyVaultKey, App.Current.Window.Handle);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to turn Windows Hello unlock on");
            enabled = false;
            _ = ShowErrorAsync(L.Get("WindowsHelloEnableFailed"));
        }

        if (!enabled)
        {
            _revertingWindowsHello = true;
            WindowsHello = false;
            _revertingWindowsHello = false;
        }
    }

    [RelayCommand]
    private async Task ChangePasswordAsync()
    {
        if (await SettingsDialogs.ChangePasswordAsync(Dialogs, _vault))
            await Dialogs.MessageAsync(L.Get("Success"), L.Get("NewPasswordApplied"));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSshAgentRunning))]
    public partial bool SshAgent { get; set; }

    /// <summary>The agent answers on its pipe. False when it is turned off or could not start.</summary>
    public bool IsSshAgentRunning => _sshAgent.IsRunning;

    /// <summary>Value for <c>SSH_AUTH_SOCK</c> or <c>IdentityAgent</c>.</summary>
    public string SshAgentPipePath => _sshAgent.PipePath;

    partial void OnSshAgentChanged(bool value)
    {
        if (_loading)
            return;

        if (value)
        {
            try
            {
                _sshAgent.Start();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "The SSH agent could not start");
                _ = ShowErrorAsync(ex.Message);
            }
        }
        else
        {
            _sshAgent.Stop();
        }

        OnPropertyChanged(nameof(IsSshAgentRunning));
        SaveSecuritySettings();
    }

    [RelayCommand]
    private void CopySshAgentPipePath() => _main.Dialogs.Copy(SshAgentPipePath);

    [ObservableProperty]
    public partial bool BrowserExtension { get; set; }

    /// <summary>Browsers allowed to ask for logins, most recently used first.</summary>
    public ObservableCollection<PairedBrowser> PairedBrowsers { get; } = [];

    partial void OnBrowserExtensionChanged(bool value)
    {
        if (_loading)
            return;

        if (value)
        {
            if (_nativeMessaging.Register())
            {
                try
                {
                    _browserServer.Start();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger.LogError(ex, "The browser server could not start");
                    _ = ShowErrorAsync(ex.Message);
                }
            }
            LoadBrowserPairings();
        }
        else
        {
            _browserServer.Stop();
            NativeMessagingRegistration.Unregister(_logger);
        }

        SaveSecuritySettings();
    }

    public void LoadBrowserPairings()
    {
        PairedBrowsers.Clear();
        foreach (var pairing in _browserPairings.GetAll().OrderByDescending(pairing => pairing.LastUsedAt))
            PairedBrowsers.Add(new PairedBrowser(pairing));
    }

    [RelayCommand]
    private void RemovePairing(PairedBrowser? browser)
    {
        if (browser is null)
            return;
        _browserPairings.Remove(browser.Id);
        _browserServer.Disconnect(browser.Id);
        PairedBrowsers.Remove(browser);
    }

    private async void SaveSecuritySettings()
    {
        if (_loading)
            return;
        var settings = _settings.Settings;
        settings.IdleLockTimeout = IdleLockTimeout;
        settings.LockOnWindowsLock = LockOnWindowsLock;
        settings.SshAgentEnabled = SshAgent;
        settings.BrowserIntegrationEnabled = BrowserExtension;
        await SaveAsync("SaveSecuritySettingsFailed");
    }

    private async Task SaveAsync(string failureKey)
    {
        try
        {
            await _settings.Save();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save the settings");
            await ShowErrorAsync(L.Get(failureKey));
        }
    }

    #endregion

    #region Backups

    /// <summary>Vault backups, newest first.</summary>
    public ObservableCollection<BackupItem> Backups { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreBackupCommand))]
    public partial bool RestoringBackup { get; set; }

    public void LoadBackups()
    {
        Backups.Clear();
        try
        {
            foreach (var backup in _vault.Backups)
                Backups.Add(new BackupItem(backup));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Failed to list vault backups");
        }
    }

    [RelayCommand]
    private void OpenBackupsFolder()
    {
        try
        {
            Directory.CreateDirectory(Constants.BackupsDirectoryPath);
            Process.Start(new ProcessStartInfo(Constants.BackupsDirectoryPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open the backups folder");
        }
    }

    private bool CanRestoreBackup(BackupItem? item) => !RestoringBackup;

    [RelayCommand(CanExecute = nameof(CanRestoreBackup))]
    private async Task RestoreBackupAsync(BackupItem? item)
    {
        if (item is null || RestoringBackup)
            return;
        if (!await Dialogs.ConfirmAsync(L.Get("RestoreBackupTitle"), L.Format("RestoreBackupConfirm", item.CreatedAt), L.Get("Restore")))
            return;

        RestoringBackup = true;
        try
        {
            // Backups made before a password change use another vault key and open only with the password of that time.
            var backup = await _vault.ReadBackup(item.Info.Path);
            while (backup is null)
            {
                if (await SettingsDialogs.AskFilePasswordAsync(Dialogs) is not { } password)
                    return;
                backup = await _vault.ReadBackup(item.Info.Path, password);
            }

            var result = await _vault.RestoreBackup(backup);
            LoadBackups();
            if (result.AnyChanges)
                await _main.ReloadVaultAsync();

            await Dialogs.MessageAsync(L.Get("Success"), result.AnyChanges
                ? L.Format("BackupRestored", result.Restored.Count, result.Reverted.Count)
                : L.Get("BackupNothingToRestore"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to restore a vault backup");
            await ShowErrorAsync(L.Get("BackupRestoreFailed"));
        }
        finally
        {
            RestoringBackup = false;
        }
    }

    #endregion

    #region Cloud sync

    public CloudAccount GoogleDrive { get; }
    public CloudAccount YandexDisk { get; }

    [ObservableProperty]
    public partial bool TransferInProgress { get; set; }

    private CloudAccount GetAccount(CloudType type) => type == CloudType.GoogleDrive ? GoogleDrive : YandexDisk;

    private void SyncService_SyncStateChanged(CloudType type, string state) =>
        App.Current.Dispatcher.TryEnqueue(() => GetAccount(type).SyncState = state);

    /// <summary>Called when the cloud page opens: which clouds are connected, and who is signed in.</summary>
    public Task LoadCloudsAsync()
    {
        var googleToken = _clouds.GetCloudService(CloudType.GoogleDrive).TokenHolder.OAuthInfo;
        GoogleDrive.IsConnected = !string.IsNullOrEmpty(googleToken.AccessToken) || !string.IsNullOrEmpty(googleToken.RefreshToken);

        var yandexToken = _clouds.GetCloudService(CloudType.YandexDisk).TokenHolder.OAuthInfo;
        YandexDisk.IsConnected = !string.IsNullOrEmpty(yandexToken.AccessToken);
        return Task.WhenAll(FetchUserInfo(GoogleDrive), FetchUserInfo(YandexDisk));
    }

    /// <summary>Remembers (or forgets, with null) the last successful sync of the account on this device.</summary>
    private async Task SaveLastSyncTime(CloudAccount account, DateTimeOffset? time)
    {
        account.LastSyncTime = time?.LocalDateTime;
        var times = _settings.Settings.LastSyncTimes;
        if (time.HasValue)
            times[account.Type] = time.Value;
        else if (!times.Remove(account.Type))
            return;

        try
        {
            await _settings.Save();
        }
        catch (Exception ex)
        {
            // Only an informational value: keep it in memory and carry on.
            _logger.LogError(ex, "Failed to save the last sync time");
        }
    }

    internal async Task SignInAsync(CloudAccount account)
    {
        try
        {
            var cloud = _clouds.GetCloudService(account.Type);
            await SettingsDialogs.RunAsync(Dialogs, L.Get("Authorizing"), L.Get("PleaseContinueAuthorizationOrCancelIt"),
                async cancellationToken =>
                {
                    var oauthInfo = await cloud.OAuthProvider.AuthorizeAsync(cancellationToken);
                    _logger.LogInformation("Authorization to {Cloud} has completed.", account.Type);
                    await cloud.TokenHolder.SetAndSaveToken(oauthInfo, cancellationToken);
                    account.IsConnected = true;
                });
            await FetchUserInfo(account);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Authorization to {Cloud} has been cancelled.", account.Type);
        }
        catch (OAuthCallbackUnavailableException ex) when (account.Type == CloudType.YandexDisk)
        {
            // Only Yandex uses a fixed, user-configurable callback port.
            _logger.LogError(ex, "Yandex Disk sign-in could not open the local callback");
            if (!_syncService.IsLocked)
                await ShowErrorAsync(L.Format("YandexDiskCallbackUnavailable", ex.Port));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cloud sign-in failed");
            if (!_syncService.IsLocked)
                await ShowErrorAsync(L.Get("CloudSignInFailed"));
        }
    }

    internal async Task SignOutAsync(CloudAccount account)
    {
        if (!account.IsConnected || account.SigningOut || TransferInProgress)
            return;

        account.SigningOut = true;
        try
        {
            var cloud = _clouds.GetCloudService(account.Type);
            await SettingsDialogs.RunAsync(Dialogs, L.Get("SigningOut"), L.Get("PleaseWait"), async cancellationToken =>
            {
                account.ProfileCancellation?.Cancel();
                // Let any in-flight token refresh settle before revoking the current token.
                await account.ProfileRequest;
                cancellationToken.ThrowIfCancellationRequested();
                await cloud.OAuthProvider.RevokeTokenAsync(cloud.TokenHolder.OAuthInfo, cancellationToken);
                await cloud.TokenHolder.RemoveToken();
                account.ProfileImage = null;
                account.UserName = null;
                account.ProfileLoaded = false;
                account.IsConnected = false;
                await SaveLastSyncTime(account, null);
            });
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Signing out of {Cloud} has been cancelled.", account.Type);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cloud sign-out failed");
            await ShowErrorAsync(L.Get("CloudSignOutFailed"));
        }
        finally
        {
            account.SigningOut = false;
        }
    }

    private Task FetchUserInfo(CloudAccount account)
    {
        if (!account.IsConnected || account.SigningOut || account.FetchingUserInfo || account.ProfileLoaded)
            return Task.CompletedTask;
        return account.ProfileRequest = LoadProfileAsync(account);
    }

    private async Task LoadProfileAsync(CloudAccount account)
    {
        using var cancellation = new CancellationTokenSource();
        account.ProfileCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            account.FetchingUserInfo = true;
            var cloud = _clouds.GetCloudService(account.Type);
            var userInfo = await cloud.GetUserInfo(token);
            token.ThrowIfCancellationRequested();
            account.UserName = userInfo.UserName;
            if (!string.IsNullOrEmpty(userInfo.ProfileUrl))
            {
                var bytes = await _imageDownloader.GetProfileImageAsync(userInfo.ProfileUrl, token);
                token.ThrowIfCancellationRequested();
                account.ProfileImage = await ImageBytes.DecodeAsync(bytes, 64);
            }
            account.ProfileLoaded = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load the cloud profile");
        }
        finally
        {
            account.ProfileCancellation = null;
            account.FetchingUserInfo = false;
        }
    }

    internal async Task SyncAsync(CloudAccount account)
    {
        if (!account.IsConnected || account.SigningOut || TransferInProgress)
            return;

        try
        {
            TransferInProgress = account.Transferring = true;
            var mergeResult = await _syncService.Synchronize(account.Type, async () => (await SettingsDialogs.AskFilePasswordAsync(Dialogs))!);
            if (_syncService.IsLocked)
                return;

            if (mergeResult.Success)
                await SaveLastSyncTime(account, DateTimeOffset.UtcNow);

            await Dialogs.MessageAsync(L.Get(mergeResult.Success ? "SyncSuccess" : "SyncFailed"), mergeResult.ToString());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Sync failed");
        }
        finally
        {
            if (!_syncService.IsLocked)
                await _main.ReloadVaultAsync();
            TransferInProgress = account.Transferring = false;
            account.SyncState = null;
        }
    }

    #endregion

    #region About

    public UpdateService Updates { get; }

    public bool IsUpdateReady => Updates.IsUpdateReady;

    public string AppVersion { get; } =
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "1.0.0";

    private void Updates_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(UpdateService.State) or nameof(UpdateService.IsUpdateReady))
            App.Current.Dispatcher.TryEnqueue(() => OnPropertyChanged(nameof(IsUpdateReady)));
    }

    #endregion
}
