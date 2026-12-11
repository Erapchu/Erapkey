using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Animation;
using System.Numerics;

namespace Erapkey.WinUI.Helpers;

/// <summary>Small functions for <c>x:Bind</c>, in place of value converters and data triggers.</summary>
public static class Ui
{
    public static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Hide(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility ShowText(string? value) => Show(!string.IsNullOrWhiteSpace(value));
    public static Visibility ShowAny(int count) => Show(count > 0);
    public static Visibility ShowNone(int count) => Show(count == 0);
    public static bool Not(bool value) => !value;

    /// <summary>Text of a secret field: the value when revealed, otherwise dots.</summary>
    public static string Mask(string? value, bool revealed) =>
        revealed ? value ?? "" : new string('●', Math.Clamp(value?.Length ?? 0, 1, 24));

    public static string MaskFixed(string? value, bool revealed, int dots) =>
        revealed ? value ?? "" : new string('●', dots);

    /// <summary>Red in the last seconds of a TOTP code, otherwise the accent colour.</summary>
    public static Microsoft.UI.Xaml.Media.Brush CriticalIf(bool critical) =>
        (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[critical ? "SystemFillColorCriticalBrush" : "AccentFillColorDefaultBrush"];

    /// <summary>
    /// Opens a page in a frame with the quick entrance Unigram uses: the page fades in while it moves 48 px into place,
    /// over 150 ms and slowing down. Sidebar pages rise from below; a step into a page comes from the right, a step
    /// back from the left. Without animations in the settings the page just appears.
    /// </summary>
    public static void Navigate(Frame frame, Type page, PageEntrance entrance)
    {
        if (!frame.Navigate(page, null, new SuppressNavigationTransitionInfo()) || frame.Content is not UIElement shown
            || !App.Current.Settings.AnimationsEnabled)
            return;

        ElementCompositionPreview.SetIsTranslationEnabled(shown, true);
        var visual = ElementCompositionPreview.GetElementVisual(shown);
        var compositor = visual.Compositor;
        var duration = TimeSpan.FromMilliseconds(150);
        // 1 - (1 - t)^3, as a cubic Bézier.
        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.33f, 1), new Vector2(0.68f, 1));

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1, easing);
        fade.Duration = duration;

        const float Distance = 48;
        var move = compositor.CreateVector3KeyFrameAnimation();
        move.InsertKeyFrame(0, entrance switch
        {
            PageEntrance.FromRight => new Vector3(Distance, 0, 0),
            PageEntrance.FromLeft => new Vector3(-Distance, 0, 0),
            _ => new Vector3(0, Distance, 0),
        });
        move.InsertKeyFrame(1, Vector3.Zero, easing);
        move.Duration = duration;

        // Hidden until the first frame of the animation, so the page never shows at its place first.
        visual.Opacity = 0;
        visual.StartAnimation("Opacity", fade);
        visual.StartAnimation("Translation", move);
    }

    public static string RevealGlyph(bool revealed) => revealed ? "\uED1A" : "\uE890";

    public static string Date(DateTime utc) =>
        utc == default ? "—" : utc.ToLocalTime().ToString("dd-MM-yyyy, HH:mm:ss");
}

/// <summary>Where a page comes in from: see <see cref="Ui.Navigate"/>.</summary>
public enum PageEntrance
{
    /// <summary>From below: a page of the sidebar.</summary>
    Rise,

    /// <summary>From the right: a step into a page.</summary>
    FromRight,

    /// <summary>From the left: a step back.</summary>
    FromLeft,
}
