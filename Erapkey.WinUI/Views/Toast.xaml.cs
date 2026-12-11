using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using System.Numerics;

namespace Erapkey.WinUI.Views;

/// <summary>What the icon of a <see cref="Toast"/> shows.</summary>
public enum ToastIcon
{
    /// <summary>Something was put on the clipboard.</summary>
    Copied,

    /// <summary>Any other short message.</summary>
    Info,
}

/// <summary>
/// A short message in the middle of the window: "Text copied", "moved to Deleted". Like Unigram's toast, it grows
/// from 85 % while it fades in over 167 ms, stays 3 s and shrinks back out; the copy icon pops in after it. A new
/// message while one is up replaces its text and starts the 3 s again. Without animations in the settings it just
/// appears and goes.
/// </summary>
public sealed partial class Toast : UserControl
{
    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(167);
    private static readonly TimeSpan IconDuration = TimeSpan.FromMilliseconds(333);
    private const float HiddenScale = 0.85f;

    private readonly DispatcherQueueTimer _timer;
    private CompositionScopedBatch? _closing;

    public Toast()
    {
        InitializeComponent();
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(3);
        _timer.Tick += (_, _) => Hide();
        Card.SizeChanged += (_, _) => Place();
        SizeChanged += (_, _) => Place();

        // The shadow Windows 11 gives flyouts; Windows 10 draws ThemeShadow poorly, so the card goes without there.
        if (Environment.OSVersion.Version.Build >= 22000)
        {
            Card.Shadow = new ThemeShadow();
            Card.Translation = new Vector3(0, 0, 32);
        }
    }

    private static bool Animate => App.Current.Settings.AnimationsEnabled;

    public void Show(string message, ToastIcon icon)
    {
        Message.Text = message;
        Icon.Glyph = icon == ToastIcon.Copied ? "" : "";
        _timer.Stop();
        _timer.Start();
        Announce(message);

        var visual = ElementCompositionPreview.GetElementVisual(Card);
        var closing = CancelClose();
        if (!Popup.IsOpen)
        {
            visual.Opacity = Animate ? 0 : 1;
            visual.Scale = Animate ? new Vector3(HiddenScale, HiddenScale, 1) : Vector3.One;
            Popup.IsOpen = true;
        }
        else if (!closing)
        {
            // Already up: only the icon plays again, so the new message is noticed.
            PlayIcon();
            return;
        }

        if (!Animate)
            return;
        // From wherever the card is now: hidden, or halfway out when it was closing.
        visual.StartAnimation("Opacity", Fade(visual.Compositor, 1));
        visual.StartAnimation("Scale", Grow(visual.Compositor, 1));
        PlayIcon();
    }

    public void Hide(bool animate = true)
    {
        _timer.Stop();
        if (!Popup.IsOpen || _closing != null)
            return;
        if (!animate || !Animate)
        {
            Popup.IsOpen = false;
            return;
        }

        var visual = ElementCompositionPreview.GetElementVisual(Card);
        _closing = visual.Compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        _closing.Completed += Closing_Completed;
        visual.StartAnimation("Opacity", Fade(visual.Compositor, 0));
        visual.StartAnimation("Scale", Grow(visual.Compositor, HiddenScale));
        _closing.End();
    }

    private void Closing_Completed(object sender, CompositionBatchCompletedEventArgs args)
    {
        if (!ReferenceEquals(sender, _closing))
            return;
        _closing = null;
        Popup.IsOpen = false;
    }

    /// <summary>Stops a running close, which the next animation then takes over. True if one was running.</summary>
    private bool CancelClose()
    {
        if (_closing == null)
            return false;
        _closing.Completed -= Closing_Completed;
        _closing = null;
        return true;
    }

    /// <summary>Centres the card in the window, and its scale on its middle.</summary>
    private void Place()
    {
        var width = Card.ActualWidth;
        var height = Card.ActualHeight;
        Popup.HorizontalOffset = Math.Round((ActualWidth - width) / 2);
        Popup.VerticalOffset = Math.Round((ActualHeight - height) / 2);
        ElementCompositionPreview.GetElementVisual(Card).CenterPoint = new Vector3((float)width / 2, (float)height / 2, 0);
    }

    /// <summary>The icon grows from half its size and overshoots a little, after the card has started to appear.</summary>
    private void PlayIcon()
    {
        if (!Animate)
            return;
        var visual = ElementCompositionPreview.GetElementVisual(Icon);
        var compositor = visual.Compositor;
        visual.CenterPoint = new Vector3((float)Icon.ActualWidth / 2, (float)Icon.ActualHeight / 2, 0);
        var overshoot = compositor.CreateCubicBezierEasingFunction(new Vector2(0.34f, 1.56f), new Vector2(0.64f, 1));
        var scale = compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0, new Vector3(0.5f, 0.5f, 1));
        scale.InsertKeyFrame(1, Vector3.One, overshoot);
        scale.DelayTime = TimeSpan.FromMilliseconds(60);
        scale.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        scale.Duration = IconDuration;
        visual.StartAnimation("Scale", scale);
    }

    // Only the final key frame: each animation starts from the current value, so a close can turn back into an open.
    private static ScalarKeyFrameAnimation Fade(Compositor compositor, float to)
    {
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, to);
        fade.Duration = FadeDuration;
        return fade;
    }

    private static Vector3KeyFrameAnimation Grow(Compositor compositor, float to)
    {
        var grow = compositor.CreateVector3KeyFrameAnimation();
        grow.InsertKeyFrame(1, new Vector3(to, to, 1));
        grow.Duration = FadeDuration;
        return grow;
    }

    /// <summary>Narrator reads the message: the toast cannot be focused, so it would otherwise never be heard.</summary>
    private void Announce(string message) =>
        FrameworkElementAutomationPeer.CreatePeerForElement(this)?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.CurrentThenMostRecent, message, "ToastShown");
}
