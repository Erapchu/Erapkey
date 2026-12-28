using Erapkey.Desktop.ViewModels;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Erapkey.Desktop.Views.Controls
{
    /// <summary>The unlock screen inside <see cref="Windows.MainWindow"/>; a new one for each unlock.</summary>
    public partial class UnlockControl : UserControl
    {
        private readonly Action _exit;
        private Window _window;

        internal UnlockViewModel ViewModel => DataContext as UnlockViewModel;

        /// <param name="exit">Leaves the application; null when it stays in the notification area instead.</param>
        public UnlockControl(UnlockViewModel viewModel, Action exit)
        {
            InitializeComponent();

            _exit = exit;
            ExitButton.Visibility = exit == null ? Visibility.Collapsed : Visibility.Visible;
            DataContext = viewModel;
        }

        /// <summary>Windows locked while the screen was showing: drop the typed password and any unlock in progress.</summary>
        internal void ResetForSessionLock()
        {
            ViewModel.Cancel();
            ClearPassword();
        }

        private void ClearPassword()
        {
            ShowPasswordButton.IsChecked = false;
            LoginPasswordBox.Clear();
            RevealedPassword.Clear();
        }

        internal void FocusPassword()
        {
            // Not at once: the box does not take focus until the window is visible and laid out.
            Dispatcher.InvokeAsync(() =>
            {
                if (IsVisible)
                    (ShowPasswordButton.IsChecked == true ? (IInputElement)RevealedPassword : LoginPasswordBox).Focus();
            }, DispatcherPriority.Input);
        }

        private void UnlockControl_Loaded(object sender, RoutedEventArgs e)
        {
            if (_window != null)
                return;

            _window = Window.GetWindow(this);
            ViewModel.OwnerHandle = new WindowInteropHelper(_window).Handle;
            _window.Activated += Window_Activated;
            ViewModel.RefreshCapsLockCommand.Execute(null);
            FocusPassword();
        }

        private void UnlockControl_Unloaded(object sender, RoutedEventArgs e)
        {
            if (_window != null)
                _window.Activated -= Window_Activated;
            _window = null;
            ViewModel.Cancel();
            ClearPassword();
        }

        private void UnlockControl_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is true)
                FocusPassword();
        }

        private void Window_Activated(object sender, EventArgs e) => ViewModel.RefreshCapsLockCommand.Execute(null);

        private void ExitButton_Click(object sender, RoutedEventArgs e) => _exit?.Invoke();

        private void PasswordBox_PasswordChanged(object sender, System.Windows.RoutedEventArgs e)
        {
            if (sender is not PasswordBox passwordBox)
                return;

            if (ViewModel is not { } model)
                return;

            var password = passwordBox.Password;
            model.Password = password;
            if (model.IsCreatingVault)
                PasswordStrengthMeter?.Schedule(() => passwordBox.Password, password.Length != 0);
        }

        private void ShowPassword_Changed(object sender, RoutedEventArgs e)
        {
            if (ShowPasswordButton.IsChecked == true)
            {
                RevealedPassword.Text = LoginPasswordBox.Password;
                RevealedPassword.Visibility = Visibility.Visible;
                LoginPasswordBox.Visibility = Visibility.Collapsed;
                PasswordLabel.Target = RevealedPassword;
                RevealedPassword.Focus();
                RevealedPassword.CaretIndex = RevealedPassword.Text.Length;
            }
            else
            {
                LoginPasswordBox.Visibility = Visibility.Visible;
                RevealedPassword.Visibility = Visibility.Collapsed;
                RevealedPassword.Clear();
                PasswordLabel.Target = LoginPasswordBox;
                LoginPasswordBox.Focus();
            }
        }

        private void RevealedPassword_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (ShowPasswordButton.IsChecked == true && LoginPasswordBox.Password != RevealedPassword.Text)
                LoginPasswordBox.Password = RevealedPassword.Text;
        }
    }
}
