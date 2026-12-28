using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Erapkey.Core.Authorization.TokenHolders;
using Erapkey.Core.Localization;
using Erapkey.Desktop.Services;
using Erapkey.Core.Settings;
using Erapkey.Desktop.ViewModels;
using Erapkey.Desktop.ViewModels.Dialogs;
using Erapkey.Desktop.Views.Helpers;
using Erapkey.Desktop.Views;
using Erapkey.Desktop.Views.Controls;
using Erapkey.Desktop.Views.Windows;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Erapkey.Windows.Session;
using Erapkey.Core.Helpers;
using Erapkey.Core.Services;
using Erapkey.Core.Services.Browser;
using Erapkey.Windows.Browser;
using Erapkey.Windows.Clipboard;
using Erapkey.Windows.WindowsHello;
using Erapkey.Windows.Updates;

namespace Erapkey.Desktop
{
    /// <summary>
    /// The application: one window that shows the unlock screen or the vault. The services are built while the unlock
    /// screen shows, each unlock gets its own scope of them, the vault locks after idle time or with Windows, and after
    /// the first unlock the application stays in the notification area.
    /// </summary>
    public partial class App : System.Windows.Application
    {
        private AppSettings _settings;
        private Exception _settingsReadError;
        private Task<ServiceProvider> _rootTask;
        private ServiceProvider _rootServices;
        private IServiceScope _vaultScope;
        private Task _pendingLock = Task.CompletedTask;
        private MainWindow _window;
        private HwndSource _traySource;
        private TrayIcon _trayIcon;
        private bool _unlocked;
        private bool _unlockedOnce;
        private bool _updatePrompted;
        private bool _exiting;

        /// <summary>The services of the current unlock (or of the unlock being prepared).</summary>
        public IServiceProvider Services => _vaultScope?.ServiceProvider;

        public App()
        {
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
            Current.DispatcherUnhandledException += Current_DispatcherUnhandledException;
        }

        private void Application_Startup(object sender, StartupEventArgs e)
        {
            Constants.EnsurePaths();
            _settings = AppSettingsService.Load(out _settingsReadError);
            LocalizationManager.Instance.Apply(_settings.Language);
            ThemeService.ApplyTheme(_settings.ThemeMode);

            // Another start of the application, Windows locking and the tray icon talk to this hidden window.
            var hiddenWindow = new HiddenInterprocessWindow(ShowVault);
            _traySource = hiddenWindow.InitWithoutShowing();
            var autoLock = new VaultAutoLock(_traySource.Handle, _settings, LockVault);
            HwndSourceHook autoLockHook = (IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                autoLock.OnWindowMessage(msg, wParam);
                return IntPtr.Zero;
            };
            _traySource.AddHook(autoLockHook);
            hiddenWindow.Closing += (_, _) =>
            {
                _trayIcon?.Dispose();
                _traySource.RemoveHook(autoLockHook);
                autoLock.Dispose();
            };

            // After the first unlock closing the window only hides it to the notification area.
            _window = new MainWindow(_settings, () => _unlockedOnce && !_exiting);
            MainWindow = _window;
            // Also when the window only hides: for the user it is closed.
            _window.Closing += (_, _) => SaveWindowState();
            _window.Closed += (_, _) => Quit();
            _window.ContentRendered += OnFirstRender;
            ShowUnlock();
            _window.Show();
        }

        /// <summary>Everything that need not hold up the first frame.</summary>
        private async void OnFirstRender(object sender, EventArgs e)
        {
            _window.ContentRendered -= OnFirstRender;
            _window.OfferWindowsHello();
            try
            {
                var services = await GetRootServicesAsync();
                // Before the unlock: the extension can pair and learn that the vault is locked.
                if (_settings.BrowserIntegrationEnabled && !_exiting)
                    StartBrowserIntegration(services);
            }
            catch (Exception ex)
            {
                Trace.TraceError("Erapkey startup failed: {0}", ex);
                if (_exiting)
                    return;

                MessageBox.Show(_window, ex.Message, Constants.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
                Quit();
            }
        }

        private void ShowUnlock()
        {
            var viewModel = new UnlockViewModel(PrepareUnlockAsync, File.Exists(Constants.PasswordsFilePath),
                WindowsHelloUnlock.IsOfferedFor(_settings.WindowsHelloEnabled));
            viewModel.Accept += OnUnlocked;
            _window.ShowUnlock(viewModel, _unlockedOnce ? null : Quit);
        }

        private void OnUnlocked()
        {
            if (_exiting || Services is not { } services)
                return;

            _window.ShowVault(services.GetRequiredService<VaultControl>());
            _unlocked = true;
            if (!_unlockedOnce)
            {
                _unlockedOnce = true;
                StartAfterFirstUnlock();
            }

            _rootServices.GetRequiredService<BrowserPipeServer>().NotifyUnlocked();
            Dispatcher.BeginInvoke(PromptUpdate, DispatcherPriority.ApplicationIdle);
        }

        /// <summary>The tray icon, updates and the SSH agent start with the first unlock.</summary>
        private void StartAfterFirstUnlock()
        {
            _trayIcon = new TrayIcon(_traySource, ShowVault, Quit, _rootServices.GetRequiredService<ILogger<TrayIcon>>());

            var updates = _rootServices.GetRequiredService<UpdateService>();
            updates.UpdateReady += (_, _) => PromptUpdate();
            updates.ExitRequested += (_, _) => Quit();
            updates.Start();

            if (_settings.SshAgentEnabled)
                StartSshAgent(_rootServices);
        }

        /// <summary>Brings the vault forward with the entry selected; asks to unlock first when needed.</summary>
        internal void ShowEntry(Guid entryId)
        {
            ShowVault();
            _window.Vault?.SelectCredential(entryId);
        }

        /// <summary>Registers the native messaging host and starts the pipe for it.</summary>
        internal static void StartBrowserIntegration(IServiceProvider services)
        {
            var logger = services.GetRequiredService<ILogger<App>>();
            if (!services.GetRequiredService<NativeMessagingRegistration>().Register())
                return;

            try
            {
                services.GetRequiredService<BrowserPipeServer>().Start();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogError(ex, "The browser server could not start");
            }
        }

        /// <summary>Offers to restart once a downloaded update is ready; asks at most once per session.</summary>
        private async void PromptUpdate()
        {
            var updates = _rootServices?.GetService<UpdateService>();
            if (_updatePrompted || updates?.State != UpdateState.ReadyToRestart)
                return;
            if (_window.Vault is not { CanShowModal: true })
                return;

            _updatePrompted = true;
            var localization = LocalizationManager.Instance;
            var choice = await MessageDialog.ShowAsync(
                localization["UpdateAvailableHeader"],
                string.Format(localization.Culture, localization["UpdateAvailablePrompt"], updates.AvailableVersion),
                MessageDialogButtons.YesNo);
            if (choice == DialogChoice.Yes)
                updates.Restart();
        }

        /// <summary>The vault service of the current unlock, or null while the vault is locked.</summary>
        internal CredentialsCryptoService UnlockedVault =>
            _unlocked ? Services?.GetService<CredentialsCryptoService>() : null;

        /// <summary>Brings the unlock screen or the vault forward, without waiting for it.</summary>
        internal void RequestUnlock() => Dispatcher.BeginInvoke(ShowVault, DispatcherPriority.Normal);

        private static void StartSshAgent(IServiceProvider services)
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
        private void ShowVault()
        {
            if (_exiting)
                return;

            _window.BringToFront();
            if (!_unlocked)
                _window.OfferWindowsHello();
        }

        /// <summary>Locks the vault: clears it from memory, closes its dialogs and shows the unlock screen.</summary>
        private async void LockVault()
        {
            if (_exiting)
                return;

            if (!_unlocked)
            {
                // The vault may still be clearing after the previous lock; the unlock screen is already there.
                _window.ResetUnlockForSessionLock();
                return;
            }

            _unlocked = false;
            var scope = _vaultScope;
            var lockFinished = new TaskCompletionSource();
            _pendingLock = lockFinished.Task;
            var clearVault = scope.ServiceProvider.GetRequiredService<CredentialsCryptoService>().LockAsync();
            _rootServices.GetRequiredService<BrowserPipeServer>().NotifyLocked();
            WindowsClipboard.ClearIfOwned();
            try
            {
                scope.ServiceProvider.GetService<SyncService>()?.CancelTransfers();
                SaveWindowState();
                _vaultScope = null;
                ShowUnlock();
                await clearVault;
            }
            catch (Exception ex)
            {
                _rootServices.GetService<ILogger<App>>()?.LogError(ex, "Locking the vault failed");
            }
            finally
            {
                _vaultScope = null;
                scope.Dispose();
                lockFinished.TrySetResult();
            }
        }

        private Task<ServiceProvider> GetRootServicesAsync() => _rootTask ??= BuildRootServicesAsync();

        private async Task<ServiceProvider> BuildRootServicesAsync()
        {
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            return _rootServices = await Task.Run(() =>
            {
                var services = AppServices.Build(_settings);
                try
                {
                    if (_settingsReadError is not null)
                    {
                        services.GetRequiredService<ILogger<AppSettingsService>>()
                            .LogError(_settingsReadError, "Failed to read settings from {Path}", Constants.CommonSettingsFilePath);
                    }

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
        }

        /// <summary>The services for the next unlock: a new scope of the root container, once the previous lock finished.</summary>
        private async Task<IServiceProvider> PrepareUnlockAsync()
        {
            var root = await GetRootServicesAsync();
            await _pendingLock;
            _vaultScope ??= root.CreateScope();
            return _vaultScope.ServiceProvider;
        }

        /// <summary>
        /// Writes the window's size and position and what changed in the vault's view (sort, theme, language, pane widths).
        /// Happens when the window closes or hides, when the vault locks and when the application leaves.
        /// </summary>
        private void SaveWindowState()
        {
            // Null when leaving before the services are built: nothing could have changed but the window's place.
            if (_rootServices?.GetService<AppSettingsService>() is not { } settingsService)
                return;

            try
            {
                var changed = _window.CaptureBounds();
                if (_window.Vault is { } vault)
                    changed |= vault.CaptureSettings();

                // Save settings and wait to avoid file corruptions
                if (changed)
                    settingsService.Save().Wait();
            }
            catch (Exception ex)
            {
                // Must not keep the vault from locking or the application from leaving.
                _rootServices.GetService<ILogger<App>>()?.LogError(ex, "Saving the window settings failed");
            }
        }

        /// <summary>Leaves the application: from the tray menu, an update, or closing the window before the first unlock.</summary>
        private void Quit()
        {
            if (_exiting)
                return;

            _exiting = true;
            Shutdown();
        }

        protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
        {
            base.OnSessionEnding(e);
            // Windows is shutting down: the window closes for good instead of hiding, and saves its state.
            if (!e.Cancel)
                _exiting = true;
        }

        private void Application_Exit(object sender, ExitEventArgs e)
        {
            WindowsClipboard.ClearIfOwned();
            _rootServices?.GetService<SshAgentServer>()?.Stop();
            _rootServices?.GetService<BrowserPipeServer>()?.Stop();
            var logger = _rootServices?.GetService<ILogger<App>>();
            logger?.LogInformation("The application is shutting down...{0}", Environment.NewLine);
        }

        private void Current_DispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            var logger = _rootServices?.GetService<ILogger<App>>();
            logger?.LogError(e.Exception, "Dispatcher unhandled exception");
        }

        private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            var logger = _rootServices?.GetService<ILogger<App>>();
            logger?.LogError(e.ExceptionObject as Exception, "Domain unhandled exception");
        }
    }
}
