using Erapkey.Core.Authorization.TokenHolders;
using Erapkey.Core.Helpers;
using Erapkey.Core.Localization;
using Erapkey.Core.Services;
using Erapkey.Core.Services.Browser;
using Erapkey.Core.Settings;
using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.Services;
using Erapkey.WinUI.ViewModels;
using Erapkey.Windows.Browser;
using Erapkey.Windows.Clipboard;
using Erapkey.Windows.Interprocess;
using Erapkey.Windows.Session;
using Erapkey.Windows.Updates;
using Erapkey.Windows.WindowsHello;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using System.Diagnostics;

namespace Erapkey.WinUI;

/// <summary>
/// The application: one window that shows the unlock screen or the vault. As in the WPF client, the services are built
/// in the background while the unlock screen shows, each unlock gets its own scope of them, the vault locks after idle time
/// or with Windows, and after the first unlock the application stays in the notification area.
/// </summary>
public sealed partial class App : Application
{
    private AppSettings _settings = null!;
    private Exception? _settingsReadError;
    private Task<ServiceProvider>? _rootTask;
    private ServiceProvider? _rootServices;
    private IServiceScope? _vaultScope;
    private Task _pendingLock = Task.CompletedTask;
    private MessageWindow? _messageWindow;
    private bool _popupCursorInstalled;
    private VaultAutoLock? _autoLock;
    private NotifyIcon? _trayIcon;
    private IntPtr _trayIconHandle;
    private bool _unlocked;
    private bool _unlockedOnce;
    private bool _locking;
    private bool _updatePrompted;
    private bool _exiting;

    public App()
    {
        Dispatcher = DispatcherQueue.GetForCurrentThread();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogError(e.ExceptionObject as Exception, "Domain unhandled exception");
        UnhandledException += (_, e) => LogError(e.Exception, "Dispatcher unhandled exception");
        InitializeComponent();
    }

    public static new App Current => (App)Application.Current;

    /// <summary>The view model of the vault on screen, for its pages (until they take theirs from the vault's services).</summary>
    public static MainViewModel Main { get; set; } = null!;

    public DispatcherQueue Dispatcher { get; }

    public MainWindow Window { get; private set; } = null!;

    /// <summary>The services of the current unlock (or of the unlock being prepared).</summary>
    public IServiceProvider? Services => _vaultScope?.ServiceProvider;

    /// <summary>The root container; null until it is built.</summary>
    public IServiceProvider? RootServices => _rootServices;

    public AppSettings Settings => _settings;

    public bool IsUnlocked => _unlocked;

    /// <summary>The vault service of the current unlock, or null while the vault is locked.</summary>
    internal CredentialsCryptoService? UnlockedVault =>
        _unlocked && !_locking ? Services?.GetService<CredentialsCryptoService>() : null;

    /// <summary>After the first unlock, closing the window hides it to the notification area.</summary>
    public bool KeepsRunningInTray => _unlockedOnce && !_exiting;

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Constants.EnsurePaths();
        _settings = AppSettingsService.Load(out _settingsReadError);
        LocalizationManager.Instance.Apply(_settings.Language);

        // Another start of the application, Windows locking and the tray icon talk to this hidden window.
        _messageWindow = new MessageWindow(Constants.InterprocessWindowName);
        _autoLock = new VaultAutoLock(_messageWindow.Handle, _settings, LockVault);
        _messageWindow.MessageReceived += OnInterprocessMessage;

        Window = new MainWindow(_settings);
        Window.Closed += (_, _) => Quit();
        Window.ShowUnlock(CreateUnlockViewModel());
        // Menus and drop-downs otherwise open with a stale busy or resize cursor (microsoft-ui-xaml #8829).
        _popupCursorInstalled = PopupCursor.Install(() => Window);
        Window.Activate();
        Window.OfferWindowsHello();
        _ = PrepareAsync();
    }

    private bool OnInterprocessMessage(int message, IntPtr wParam, IntPtr lParam)
    {
        if (message == RunningInstance.ShowMainWindowMessage)
        {
            ShowVault();
            return true;
        }

        _autoLock?.OnWindowMessage(message, wParam);
        return false;
    }

    private Task<ServiceProvider> GetRootServicesAsync() => _rootTask ??= BuildRootServicesAsync();

    private async Task<ServiceProvider> BuildRootServicesAsync()
    {
        var host = new WinUIVaultHost(this);
        var settings = _settings;
        var settingsReadError = _settingsReadError;
        _rootServices = await Task.Run(() =>
        {
            var services = AppServices.Build(settings, host);
            try
            {
                if (settingsReadError is not null)
                {
                    services.GetRequiredService<ILogger<AppSettingsService>>()
                        .LogError(settingsReadError, "Failed to read settings from {Path}", Constants.CommonSettingsFilePath);
                }

                // Warm up what the first unlock needs.
                services.GetRequiredService<ILogger<UnlockViewModel>>();
                _ = services.GetRequiredService<GoogleDriveTokenHolder>().OAuthInfo;
                return services;
            }
            catch
            {
                services.Dispose();
                throw;
            }
        });
        FavIconImages.Initialize(_rootServices.GetRequiredService<FavIconCollector>());
        if (!_popupCursorInstalled)
            _rootServices.GetRequiredService<ILogger<App>>().LogWarning("SetWinEventHook failed: menus may open with a stale cursor");
        return _rootServices;
    }

    private async Task PrepareAsync()
    {
        try
        {
            var services = await GetRootServicesAsync();
            // Before the unlock: the extension can pair and learn that the vault is locked.
            if (_settings.BrowserIntegrationEnabled)
                StartBrowserIntegration(services);
        }
        catch (Exception ex)
        {
            Trace.TraceError("Erapkey startup failed: {0}", ex);
            Window.ShowStartupError(ex.Message);
        }
    }

    /// <summary>The services for the next unlock: a new scope of the root container, once the previous lock finished.</summary>
    private async Task<IServiceProvider> PrepareUnlockAsync()
    {
        var root = await GetRootServicesAsync();
        await _pendingLock;
        _vaultScope ??= root.CreateScope();
        return _vaultScope.ServiceProvider;
    }

    private UnlockViewModel CreateUnlockViewModel()
    {
        var vaultExists = File.Exists(Constants.PasswordsFilePath);
        var viewModel = new UnlockViewModel(PrepareUnlockAsync, vaultExists,
            vaultExists && WindowsHelloUnlock.IsOfferedFor(_settings.WindowsHelloEnabled));
        viewModel.Accepted += OnUnlocked;
        return viewModel;
    }

    private void OnUnlocked()
    {
        if (_exiting || _rootServices is null || Services is null)
            return;

        _unlocked = true;
        if (!_unlockedOnce)
        {
            _unlockedOnce = true;
            StartAfterFirstUnlock(_rootServices);
        }

        Window.ShowShell(Services);
        _rootServices.GetRequiredService<BrowserPipeServer>().NotifyUnlocked();
        Dispatcher.TryEnqueue(DispatcherQueuePriority.Low, PromptUpdate);
    }

    /// <summary>The tray icon, updates and the SSH agent start with the first unlock, as in the WPF client.</summary>
    private void StartAfterFirstUnlock(IServiceProvider services)
    {
        _trayIconHandle = NotifyIcon.LoadSmallIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "pass-man.ico"));
        _trayIcon = new NotifyIcon(_messageWindow!, _trayIconHandle, Constants.DisplayName, ShowVault,
            () => new (string, Action)[] { (L.Get("Exit"), Quit) });

        var updates = services.GetRequiredService<UpdateService>();
        updates.UpdateReady += (_, _) => PromptUpdate();
        updates.ExitRequested += (_, _) => Quit();
        updates.Start();

        if (_settings.SshAgentEnabled)
            StartSshAgent(services);
    }

    /// <summary>Registers the native messaging host and starts the pipe for it.</summary>
    internal static void StartBrowserIntegration(IServiceProvider services)
    {
        if (!services.GetRequiredService<NativeMessagingRegistration>().Register())
            return;

        try
        {
            services.GetRequiredService<BrowserPipeServer>().Start();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            services.GetRequiredService<ILogger<App>>().LogError(ex, "The browser server could not start");
        }
    }

    internal static void StartSshAgent(IServiceProvider services)
    {
        try
        {
            services.GetRequiredService<SshAgentServer>().Start();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            services.GetRequiredService<ILogger<App>>().LogError(ex, "The SSH agent could not start");
        }
    }

    /// <summary>Brings the window forward: the vault, or the unlock screen while it is locked.</summary>
    public void ShowVault()
    {
        if (_locking || _exiting)
            return;

        Window.BringToFront();
        if (!_unlocked)
            Window.OfferWindowsHello();
    }

    /// <summary>Brings the vault forward with the entry selected; shows the unlock screen first when needed.</summary>
    internal void ShowEntry(Guid entryId)
    {
        ShowVault();
        if (_unlocked)
            Window.SelectEntry(entryId);
    }

    /// <summary>Locks the vault: clears it from memory, closes dialogs and shows the unlock screen.</summary>
    public async void LockVault()
    {
        if (!_unlocked)
        {
            Window.ResetUnlockForSessionLock();
            return;
        }

        _locking = true;
        _unlocked = false;
        var scope = _vaultScope!;
        _vaultScope = null;
        var finished = new TaskCompletionSource();
        _pendingLock = finished.Task;
        var clearVault = scope.ServiceProvider.GetRequiredService<CredentialsCryptoService>().LockAsync();
        _rootServices!.GetRequiredService<BrowserPipeServer>().NotifyLocked();
        WindowsClipboard.ClearIfOwned();
        try
        {
            scope.ServiceProvider.GetService<SyncService>()?.CancelTransfers();
            Window.Dialogs.CloseAll();
            await SaveWindowStateAsync();
            Window.ShowUnlock(CreateUnlockViewModel());
            await clearVault;
        }
        catch (Exception ex)
        {
            LogError(ex, "Locking the vault failed");
        }
        finally
        {
            scope.Dispose();
            _locking = false;
            finished.TrySetResult();
        }
    }

    /// <summary>Strings are read when views load: the window content is built again in the new language, on the same vault.</summary>
    public void ChangeLanguage(string language)
    {
        LocalizationManager.Instance.Apply(language);
        if (_unlocked && Services is { } services)
            Window.ShowShell(services, openSettings: true);
        else
            Window.ShowUnlock(CreateUnlockViewModel());
    }

    /// <summary>Offers to restart once a downloaded update is ready; asks at most once per session.</summary>
    private async void PromptUpdate()
    {
        var updates = _rootServices?.GetService<UpdateService>();
        if (_updatePrompted || updates?.State != UpdateState.ReadyToRestart)
            return;
        if (!_unlocked || !Window.CanShowDialog)
            return;

        _updatePrompted = true;
        if (await Window.Dialogs.AskAsync(L.Get("UpdateAvailableHeader"), L.Format("UpdateAvailablePrompt", updates.AvailableVersion)))
            updates.Restart();
    }

    /// <summary>
    /// Reads the window bounds here, on the UI thread, and writes the file on the thread pool: the task does not need
    /// the UI thread to finish, so <see cref="Quit"/> can wait for it.
    /// </summary>
    private Task SaveWindowStateAsync()
    {
        if (_rootServices?.GetService<AppSettingsService>() is not { } settingsService)
            return Task.CompletedTask;

        try
        {
            if (!Window.CaptureState(_settings))
                return Task.CompletedTask;
        }
        catch (Exception ex)
        {
            LogError(ex, "Reading the window state failed");
            return Task.CompletedTask;
        }

        return Task.Run(async () =>
        {
            try
            {
                await settingsService.Save();
            }
            catch (Exception ex)
            {
                LogError(ex, "Saving the window settings failed");
            }
        });
    }

    /// <summary>Leaves the application: from the tray menu, an update, or closing the window before the first unlock.</summary>
    public void Quit()
    {
        if (_exiting)
            return;

        _exiting = true;
        Window.Dialogs.CloseAll();
        // Wait for the save so the settings file is not cut short. The save runs on the thread pool, so blocking the UI
        // thread here cannot hold it up; the time limit only guards against a stuck disk.
        SaveWindowStateAsync().Wait(TimeSpan.FromSeconds(5));
        WindowsClipboard.ClearIfOwned();
        _rootServices?.GetService<SshAgentServer>()?.Stop();
        _rootServices?.GetService<BrowserPipeServer>()?.Stop();
        _trayIcon?.Dispose();
        NotifyIcon.DestroyIcon(_trayIconHandle);
        _autoLock?.Dispose();
        _messageWindow?.Dispose();
        _rootServices?.GetService<ILogger<App>>()?.LogInformation("The application is shutting down...{0}", Environment.NewLine);
        Window.Close();
        Exit();
    }

    private void LogError(Exception? exception, string message)
    {
        var logger = _rootServices?.GetService<ILogger<App>>();
        logger?.LogError(exception, message);
    }
}
