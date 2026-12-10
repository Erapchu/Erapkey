using Erapkey.Core.Localization;
using Microsoft.UI.Xaml.Markup;

namespace Erapkey.WinUI.Helpers;

/// <summary>
/// A localized string from Erapkey.Language: <c>Text="{h:Loc Key=AllPasswords}"</c>.
/// Read once when the page loads; a language change rebuilds the window.
/// </summary>
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed partial class Loc : MarkupExtension
{
    public string Key { get; set; } = "";

    protected override object ProvideValue() => L.Get(Key);
}

public static class L
{
    public static string Get(string key) => LocalizationManager.Instance[key];

    public static string Format(string key, params object?[] args) =>
        string.Format(LocalizationManager.Instance.Culture, Get(key), args);

    /// <summary>A count with its plural form: <c>{key}One</c>, <c>{key}Few</c> or <c>{key}Many</c>.</summary>
    public static string Plural(int count, string key)
    {
        var form = "Many";
        if (LocalizationManager.Instance.Culture.TwoLetterISOLanguageName == "ru")
        {
            var lastTwo = count % 100;
            var last = count % 10;
            if (last == 1 && lastTwo != 11)
                form = "One";
            else if (last is >= 2 and <= 4 && lastTwo is < 12 or > 14)
                form = "Few";
        }
        else if (count == 1)
        {
            form = "One";
        }
        return Format(key + form, count);
    }
}
