using Erapkey.Desktop.Helpers;
using Erapkey.Desktop.ViewModels;
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Erapkey.Desktop.Views.Controls
{
    /// <summary>
    /// A short message in the middle of the vault: "Text copied", "moved to Deleted". It grows from 85 % while it fades
    /// in, stays two seconds and goes the same way. A new message while one is up replaces its text and starts the two
    /// seconds again. Without animations it just appears and goes.
    /// </summary>
    public partial class Toast : UserControl
    {
        private const double HiddenScale = 0.85;
        private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(167);

        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
        private int _version;

        public Toast()
        {
            InitializeComponent();
            _timer.Tick += (_, _) => Hide();
        }

        internal void Show(string message, StatusKind kind)
        {
            _version++;
            Message.Text = message;
            Icon.Text = kind == StatusKind.Copied ? "\uE8C8" : "\uE946";
            _timer.Stop();
            _timer.Start();

            var animate = UiAnimations.ShouldAnimate(this);
            if (Visibility != Visibility.Visible)
            {
                Card.BeginAnimation(OpacityProperty, null);
                SetScaleAnimation(null);
                Card.Opacity = animate ? 0 : 1;
                CardScale.ScaleX = CardScale.ScaleY = animate ? HiddenScale : 1;
                Visibility = Visibility.Visible;
            }

            // From wherever the card is now: hidden, or halfway out when it was closing.
            if (animate)
                Animate(1, 1);
            Announce(message);
        }

        /// <summary>Takes the message away at once, when the vault locks.</summary>
        internal void Dismiss()
        {
            _version++;
            _timer.Stop();
            Visibility = Visibility.Collapsed;
        }

        private void Hide()
        {
            _timer.Stop();
            if (!UiAnimations.ShouldAnimate(this))
            {
                Visibility = Visibility.Collapsed;
                return;
            }

            var version = ++_version;
            Animate(0, HiddenScale, () =>
            {
                // A message that came meanwhile keeps the card.
                if (version == _version)
                    Visibility = Visibility.Collapsed;
            });
        }

        private void Animate(double opacity, double scale, Action completed = null)
        {
            var fade = CreateAnimation(opacity);
            if (completed != null)
                fade.Completed += (_, _) => completed();
            Card.BeginAnimation(OpacityProperty, fade);
            SetScaleAnimation(CreateAnimation(scale));
        }

        private void SetScaleAnimation(DoubleAnimation animation)
        {
            CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }

        private static DoubleAnimation CreateAnimation(double to) => new(to, FadeDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        /// <summary>Narrator reads the message: the card cannot be focused, so it would otherwise never be heard.</summary>
        private void Announce(string message) =>
            UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseNotificationEvent(
                AutomationNotificationKind.Other, AutomationNotificationProcessing.CurrentThenMostRecent, message, "ToastShown");
    }
}
