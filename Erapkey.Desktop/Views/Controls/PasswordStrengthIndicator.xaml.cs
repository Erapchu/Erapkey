using Erapkey.Core.Localization;
using Erapkey.Core.Services;
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace Erapkey.Desktop.Views.Controls
{
    public partial class PasswordStrengthIndicator : UserControl
    {
        private readonly DispatcherTimer _delay;
        private Func<string> _readInput;
        private PasswordStrength _shown;
        private int _inputVersion;
        private bool _estimating;

        public PasswordStrengthIndicator()
        {
            InitializeComponent();
            _delay = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _delay.Tick += UpdateEstimate;
            Unloaded += (_, _) => CancelEstimate();
        }

        // Debounce without copying passwords into binding properties or capturing their values in closures.
        internal void Schedule(Func<string> readInput, bool hasInput)
        {
            _inputVersion++;
            _delay.Stop();
            _readInput = hasInput ? readInput : null;
            if (hasInput)
                _delay.Start();
            else
                Render(PasswordStrength.Empty);
        }

        private void CancelEstimate()
        {
            Schedule(null, hasInput: false);
        }

        private async void UpdateEstimate(object sender, EventArgs e)
        {
            _delay.Stop();
            if (_estimating || _readInput is null)
                return;

            var readInput = _readInput;
            _readInput = null;
            if (!IsVisible)
                return;

            var version = _inputVersion;
            _estimating = true;
            try
            {
                // Read the WPF input on the dispatcher, but run pattern matching off the UI thread.
                var password = readInput();
                var strength = await Task.Run(() => PasswordStrengthEstimator.Evaluate(password));
                if (version == _inputVersion && IsVisible)
                    Render(strength);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException)
            {
                // A failed advisory estimate must not prevent entering or saving the password.
                // Do not log exceptions from an estimator that has seen plaintext.
                if (version == _inputVersion)
                    Render(PasswordStrength.Empty);
            }
            finally
            {
                _estimating = false;
                if (_readInput is not null && !_delay.IsEnabled)
                    _delay.Start();
            }
        }

        private void Render(PasswordStrength strength)
        {
            if (_shown == strength)
                return;

            _shown = strength;
            Display.Visibility = strength == PasswordStrength.Empty ? Visibility.Collapsed : Visibility.Visible;
            if (strength == PasswordStrength.Empty)
                return;

            StrengthText.SetBinding(TextBlock.TextProperty, new Binding($"[PasswordStrength{strength}]")
            {
                Source = LocalizationManager.Instance,
                Mode = BindingMode.OneWay
            });
            StrengthBar.Visibility = strength == PasswordStrength.NotRated ? Visibility.Collapsed : Visibility.Visible;
            if (strength == PasswordStrength.NotRated)
                return;

            StrengthBar.Value = (int)strength;
            StrengthBar.SetResourceReference(ForegroundProperty, strength switch
            {
                PasswordStrength.VeryWeak or PasswordStrength.Weak => "SystemFillColorCriticalBrush",
                PasswordStrength.Fair => "SystemFillColorCautionBrush",
                _ => "AccentFillColorDefaultBrush"
            });
        }
    }
}
