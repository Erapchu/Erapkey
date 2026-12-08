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

    public static string RevealGlyph(bool revealed) => revealed ? "\uED1A" : "\uE890";

    public static string Date(DateTime utc) =>
        utc == default ? "—" : utc.ToLocalTime().ToString("dd-MM-yyyy, HH:mm:ss");
}
