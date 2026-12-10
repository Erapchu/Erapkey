using Microsoft.UI.Xaml;

namespace Erapkey.WinUI.Helpers;

/// <summary>Small functions for <c>x:Bind</c>, in place of WPF converters and data triggers.</summary>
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

    /// <summary>The page transition, or none when animations are turned off in the settings.</summary>
    public static Microsoft.UI.Xaml.Media.Animation.NavigationTransitionInfo Transition(Microsoft.UI.Xaml.Media.Animation.NavigationTransitionInfo info) =>
        App.Current.Settings.AnimationsEnabled ? info : new Microsoft.UI.Xaml.Media.Animation.SuppressNavigationTransitionInfo();

    /// <summary>
    /// Fades a page in while it rises 48 px into place, over 150 ms and slowing down: the quick entrance Unigram
    /// gives its top-level pages. Nothing when animations are turned off in the settings.
    /// </summary>
    public static void RiseIn(UIElement page)
    {
        if (!App.Current.Settings.AnimationsEnabled)
            return;
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(page, true);
        var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(page);
        var compositor = visual.Compositor;
        var duration = TimeSpan.FromMilliseconds(150);
        // 1 - (1 - t)^3, as a cubic Bézier.
        var easing = compositor.CreateCubicBezierEasingFunction(new System.Numerics.Vector2(0.33f, 1), new System.Numerics.Vector2(0.68f, 1));

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1, easing);
        fade.Duration = duration;

        var rise = compositor.CreateVector3KeyFrameAnimation();
        rise.InsertKeyFrame(0, new System.Numerics.Vector3(0, 48, 0));
        rise.InsertKeyFrame(1, System.Numerics.Vector3.Zero, easing);
        rise.Duration = duration;

        // Hidden until the first frame of the animation, so the page never shows at its place first.
        visual.Opacity = 0;
        visual.StartAnimation("Opacity", fade);
        visual.StartAnimation("Translation", rise);
    }

    public static string RevealGlyph(bool revealed) => revealed ? "\uED1A" : "\uE890";

    public static string Date(DateTime utc) =>
        utc == default ? "—" : utc.ToLocalTime().ToString("dd-MM-yyyy, HH:mm:ss");
}
