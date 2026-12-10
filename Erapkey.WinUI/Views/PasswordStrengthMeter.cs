using Erapkey.Core.Services;
using Erapkey.WinUI.Helpers;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Erapkey.WinUI.Views;

/// <summary>
/// A local estimate of a password's strength under a password field, as the WPF PasswordStrengthIndicator:
/// 250 ms after the last keystroke, computed off the UI thread, never stored in a bindable property.
/// </summary>
public sealed partial class PasswordStrengthMeter : UserControl
{
    private readonly DispatcherQueueTimer _delay;
    private readonly StackPanel _display;
    private readonly TextBlock _text;
    private readonly ProgressBar _bar;
    private Func<string>? _readInput;
    private PasswordStrength _shown;
    private int _inputVersion;
    private bool _estimating;

    public PasswordStrengthMeter()
    {
        IsTabStop = false;
        _text = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
        };
        _bar = new ProgressBar { Margin = new Thickness(0, 4, 0, 0), Minimum = 0, Maximum = 5 };
        _display = new StackPanel { Visibility = Visibility.Collapsed };
        _display.Children.Add(_text);
        _display.Children.Add(_bar);
        Content = _display;

        _delay = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _delay.Interval = TimeSpan.FromMilliseconds(250);
        _delay.IsRepeating = false;
        _delay.Tick += (_, _) => UpdateEstimate();
        Unloaded += (_, _) => Schedule(null, hasInput: false);
    }

    /// <summary>Debounces without copying the password: <paramref name="readInput"/> reads the field when the estimate runs.</summary>
    public void Schedule(Func<string>? readInput, bool hasInput)
    {
        _inputVersion++;
        _delay.Stop();
        _readInput = hasInput ? readInput : null;
        if (hasInput)
            _delay.Start();
        else
            Render(PasswordStrength.Empty);
    }

    private async void UpdateEstimate()
    {
        _delay.Stop();
        if (_estimating || _readInput is null)
            return;

        var readInput = _readInput;
        _readInput = null;
        if (Visibility != Visibility.Visible)
            return;

        var version = _inputVersion;
        _estimating = true;
        try
        {
            var password = readInput();
            var strength = await Task.Run(() => PasswordStrengthEstimator.Evaluate(password));
            if (version == _inputVersion)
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
            if (_readInput is not null)
                _delay.Start();
        }
    }

    private void Render(PasswordStrength strength)
    {
        if (_shown == strength)
            return;

        _shown = strength;
        _display.Visibility = strength == PasswordStrength.Empty ? Visibility.Collapsed : Visibility.Visible;
        if (strength == PasswordStrength.Empty)
            return;

        _text.Text = L.Get($"PasswordStrength{strength}");
        AutomationProperties.SetName(_bar, _text.Text);
        _bar.Visibility = strength == PasswordStrength.NotRated ? Visibility.Collapsed : Visibility.Visible;
        if (strength == PasswordStrength.NotRated)
            return;

        _bar.Value = (int)strength;
        _bar.ShowError = strength is PasswordStrength.VeryWeak or PasswordStrength.Weak;
        _bar.ShowPaused = strength == PasswordStrength.Fair;
    }
}
