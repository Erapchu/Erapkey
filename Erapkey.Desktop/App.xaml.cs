using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Erapkey.Core.Authorization.TokenHolders;
using Erapkey.Desktop.Extensions;
using Erapkey.Desktop.Helpers;
using Erapkey.Core.Localization;
using Erapkey.Desktop.Services;
using Erapkey.Core.Settings;
using Erapkey.Desktop.ViewModels;
using Erapkey.Desktop.ViewModels.Dialogs;
using Erapkey.Desktop.Views.Helpers;
using Erapkey.Desktop.Views;
using Erapkey.Desktop.Views.Windows;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : System.Windows.Application
    {
        private ServiceProvider _rootServices;
        private IServiceScope _vaultScope;
        private MainWindow _vaultWindow;
        private LoginWindow _loginWindow;
        private bool _locking;
        private bool _updatePrompted;

        public IServiceProvider Services { get; private set; }

        public App()
        {
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
            Current.DispatcherUnhandledException += Current_DispatcherUnhandledException;
        }

        private void Application_Startup(object sender, StartupEventArgs e)
        {
            Constants.EnsurePaths();
            var settings = AppSettingsService.Load(out var settingsReadError);
            LocalizationManager.Instance.Apply(settings.Language);
            ThemeService.ApplyTheme(settings.ThemeMode);

            var preparation = new Lazy<Task<IServiceProvider>>(() => PrepareLoginAsync(settings, settingsReadError));
            var loginViewModel = new LoginWindowViewModel(
                () => preparation.Value, File.Exists(Constants.PasswordsFilePath), WindowsHelloUnlock.IsOfferedFor(settings.WindowsHelloEnabled));
            var loginWindow = new LoginWindow(loginViewModel);
            _loginWindow = loginWindow;

            var hiw = new HiddenInterprocessWindow(ShowVault);
            var traySource = hiw.InitWithoutShowing();
            var autoLock = new VaultAutoLock(traySource.Handle, settings, LockVault);
            HwndSourceHook autoLockHook = (IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                autoLock.OnWindowMessage(msg, wParam);
                return IntPtr.Zero;
            };
            traySource.AddHook(autoLockHook);
            hiw.Closing += (_, _) =>
            {
                traySource.RemoveHook(autoLockHook);
                autoLock.Dispose();
            };

            async void OnLoginContentRendered(object sender, EventArgs args)
            {
                loginWindow.ContentRendered -= OnLoginContentRendered;
                try
                {
                    await preparation.Value;
                    // Before the unlock: the extension can pair and learn that the vault is locked.
                    if (settings.BrowserIntegrationEnabled)
                        StartBrowserIntegration(_rootServices);
                }
                catch (Exception ex)
                {
                    Trace.TraceError("Erapkey startup failed: {0}", ex);
                    if (loginWindow.IsVisible)
                    {
                        MessageBox.Show(loginWindow, ex.Message, Constants.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
                        loginWindow.Close();
                    }
                }
            }

            loginWindow.ContentRendered += OnLoginContentRendered;
            if (loginWindow.ShowDialog() != true)
            {
                Shutdown();
                return;
            }

            _loginWindow = null;
            var trayIcon = new TrayIcon(traySource, ShowVault, _rootServices.GetRequiredService<ILogger<TrayIcon>>());
            hiw.Closing += (_, _) => trayIcon.Dispose();

            var updates = _rootServices.GetRequiredService<UpdateService>();
            updates.UpdateReady += (_, _) => PromptUpdate();
            updates.ExitRequested += (_, _) => Shutdown();
            updates.Start();

            if (settings.SshAgentEnabled)
                StartSshAgent(_rootServices);

            OpenVault();
        }

        private void OpenVault()
        {
            _vaultWindow = Services.GetRequiredService<MainWindow>();
            MainWindow = _vaultWindow;
            _vaultWindow.Show();
            _rootServices.GetRequiredService<BrowserPipeServer>().NotifyUnlocked();
            Dispatcher.BeginInvoke(PromptUpdate, DispatcherPriority.ApplicationIdle);
        }

        /// <summary>Brings the vault forward with the entry selected; asks to unlock first when needed.</summary>
        internal void ShowEntry(Guid entryId)
        {
            ShowVault();
            _vaultWindow?.SelectCredential(entryId);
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
            if (_vaultWindow is not { CanShowModal: true })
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
            _vaultWindow != null && !_locking ? Services?.GetService<CredentialsCryptoService>() : null;

        /// <summary>Shows the unlock window, or brings the vault forward, without waiting for it.</summary>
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

        internal bool ShowUnlockIfLocked()
        {
            if (_vaultWindow != null)
                return false;

            ShowVault();
            return true;
        }

        private void ShowVault()
        {
            if (_locking)
                return;

            if (_vaultWindow != null)
            {
                _vaultWindow.BringToFrontAndActivate();
                return;
            }

            if (_loginWindow != null)
            {
                _loginWindow.Activate();
                return;
            }

            _vaultScope = _rootServices.CreateScope();
            Services = _vaultScope.ServiceProvider;
            var login = new LoginWindow(new LoginWindowViewModel(() => Task.FromResult(Services), true,
                _rootServices.GetRequiredService<WindowsHelloUnlock>().IsOffered));
            _loginWindow = login;
            var accepted = login.ShowDialog() == true;
            _loginWindow = null;
            if (accepted)
                OpenVault();
            else
            {
                _vaultScope.Dispose();
                _vaultScope = null;
                Services = null;
            }
        }

        private async void LockVault()
        {
            if (_vaultWindow == null)
            {
                _loginWindow?.ResetForSessionLock();
                return;
            }

            _locking = true;
            var window = _vaultWindow;
            _vaultWindow = null;
            var scope = _vaultScope;
            _vaultScope = null;
            Services = null;
            var clearVault = scope.ServiceProvider.GetRequiredService<CredentialsCryptoService>().LockAsync();
            _rootServices.GetRequiredService<BrowserPipeServer>().NotifyLocked();
            WindowsClipboard.ClearIfOwned();
            try
            {
                scope.ServiceProvider.GetService<SyncService>()?.CancelTransfers();
                window.CloseForVaultLock();
                MainWindow = null;
                await clearVault;
            }
            finally
            {
                scope.Dispose();
                _locking = false;
            }
        }

        private async Task<IServiceProvider> PrepareLoginAsync(AppSettings settings, Exception settingsReadError)
        {
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            _rootServices = await Task.Run(() =>
            {
                var services = AppServices.Build(settings);
                try
                {
                    if (settingsReadError is not null)
                    {
                        services.GetRequiredService<ILogger<AppSettingsService>>()
                            .LogError(settingsReadError, "Failed to read settings from {Path}", Constants.CommonSettingsFilePath);
                    }

                    services.GetRequiredService<ILogger<LoginWindowViewModel>>();
                    _ = services.GetRequiredService<GoogleDriveTokenHolder>().OAuthInfo;
                    return services;
                }
                catch
                {
                    services.Dispose();
                    throw;
                }
            });
            _vaultScope = _rootServices.CreateScope();
            Services = _vaultScope.ServiceProvider;
            return Services;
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
