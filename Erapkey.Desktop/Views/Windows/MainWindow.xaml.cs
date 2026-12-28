using Erapkey.Core.Settings;
using Erapkey.Desktop.Extensions;
using Erapkey.Desktop.Helpers;
using Erapkey.Desktop.ViewModels;
using Erapkey.Desktop.Views.Controls;
using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace Erapkey.Desktop.Views.Windows
{
    /// <summary>
    /// The only main window, for as long as the application runs. It shows <see cref="UnlockControl"/> or
    /// <see cref="VaultControl"/>. Closing it leaves the application before the first unlock and hides it to the
    /// notification area afterwards.
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly AppSettings _settings;
        private readonly Func<bool> _keepsRunning;

        /// <param name="settings">The saved size and position.</param>
        /// <param name="keepsRunning">Whether closing the window only hides it.</param>
        public MainWindow(AppSettings settings, Func<bool> keepsRunning)
        {
            InitializeComponent();
            _settings = settings;
            _keepsRunning = keepsRunning;

            // The default size may not fit a small screen.
            Width = Math.Max(MinWidth, Math.Min(Width, SystemParameters.WorkArea.Width));
            Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height));

            if (settings.MainWindowSettings is { } saved &&
                WindowPositionHelper.CheckIsOnAnyScreen(new Rect(saved.Left, saved.Top, saved.Width, saved.Height)))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = saved.Left;
                Top = saved.Top;
                Width = saved.Width;
                Height = saved.Height;
            }
        }

        /// <summary>The unlocked vault, or null while the unlock screen shows.</summary>
        internal VaultControl Vault => Body.Content as VaultControl;

        private UnlockControl Unlock => Body.Content as UnlockControl;

        /// <summary>Shows the unlock screen in place of the vault, whose dialogs close.</summary>
        internal void ShowUnlock(UnlockViewModel viewModel, Action exit)
        {
            if (Vault is { } vault)
            {
                vault.CloseForVaultLock();
                CloseOwnedWindows();
            }

            Body.Content = new UnlockControl(viewModel, exit);
        }

        internal void ShowVault(VaultControl vault) => Body.Content = vault;

        internal void ResetUnlockForSessionLock() => Unlock?.ResetForSessionLock();

        /// <summary>Offers Windows Hello if the unlock screen has not offered it yet.</summary>
        internal void OfferWindowsHello()
        {
            if (IsVisible)
                Unlock?.ViewModel.OfferWindowsHelloOnce();
        }

        internal void BringToFront()
        {
            this.BringToFrontAndActivate();
            Unlock?.FocusPassword();
        }

        /// <summary>
        /// Closes what was opened over the vault: menus, message windows and system dialogs (choosing a file for an SSH
        /// key). They would otherwise stay over the unlock screen and finish their work on a locked vault.
        /// </summary>
        private void CloseOwnedWindows()
        {
            // By placement, not by the native owner: a menu opened while the window is in the background has none.
            // The tray menu belongs to no window and stays.
            var popups = PresentationSource.CurrentSources.OfType<HwndSource>()
                .Select(source => (source.RootVisual as FrameworkElement)?.Parent)
                .OfType<Popup>()
                .Where(popup => GetWindow((popup.Child as ContextMenu)?.PlacementTarget ?? popup) == this)
                .ToList();
            foreach (var popup in popups)
                popup.IsOpen = false;

            foreach (var window in OwnedWindows.Cast<Window>().ToList())
                window.Close();
            WinApiProvider.CloseSystemDialogs(new WindowInteropHelper(this).Handle);
        }

        /// <summary>Copies the size, position and state of the window to the settings, without writing the file.</summary>
        /// <returns>Whether anything changed.</returns>
        internal bool CaptureBounds()
        {
            // Avoid minimized state
            if (WindowState == WindowState.Minimized)
                return false;

            var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            if (bounds.IsEmpty)
                return false;

            var current = new WindowSettings
            {
                Left = bounds.Left,
                Top = bounds.Top,
                Width = bounds.Width,
                Height = bounds.Height,
                WindowState = (WindowPlacementState)WindowState
            };
            if (current.Equals(_settings.MainWindowSettings))
                return false;

            _settings.MainWindowSettings = current;
            return true;
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!_keepsRunning())
                return;

            Hide();
            ShowInTaskbar = false;
            e.Cancel = true;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            Loaded -= Window_Loaded;
            WindowState = (WindowState)(_settings.MainWindowSettings?.WindowState ?? WindowPlacementState.Normal);
        }
    }
}
