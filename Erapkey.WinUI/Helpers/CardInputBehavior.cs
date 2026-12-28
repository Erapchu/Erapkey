using Erapkey.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Helpers;

/// <summary>
/// Keeps a card field to what the user may enter, whether typed or pasted: <c>h:CardInputBehavior.Kind="Number"</c>
/// on a TextBox or PasswordBox. The rules are in <see cref="CardInput"/>, shared with the WPF client.
/// </summary>
public static class CardInputBehavior
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.RegisterAttached(
        "Kind", typeof(string), typeof(CardInputBehavior), new PropertyMetadata("", OnKindChanged));

    // The text after the last formatting, to tell typing from deleting.
    private static readonly DependencyProperty LastTextProperty = DependencyProperty.RegisterAttached(
        "LastText", typeof(string), typeof(CardInputBehavior), new PropertyMetadata(""));

    public static string GetKind(DependencyObject element) => (string)element.GetValue(KindProperty);

    public static void SetKind(DependencyObject element, string value) => element.SetValue(KindProperty, value);

    private static CardInputKind Kind(DependencyObject element) =>
        Enum.TryParse<CardInputKind>(GetKind(element), out var kind) ? kind : CardInputKind.None;

    private static void OnKindChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        switch (element)
        {
            case TextBox box:
                box.TextChanging -= Box_TextChanging;
                box.TextChanging += Box_TextChanging;
                break;
            case PasswordBox password:
                password.PasswordChanging -= Password_PasswordChanging;
                password.PasswordChanging += Password_PasswordChanging;
                break;
        }
    }

    private static void Box_TextChanging(TextBox box, TextBoxTextChangingEventArgs args)
    {
        var text = box.Text ?? "";
        var lastText = (string)box.GetValue(LastTextProperty);
        if (text == lastText)
            return;

        // Text set from the model (a draft being opened) is left as stored: values saved before
        // these rules, such as an expiry "12/2029", must not be cut. Only the user's input is formatted.
        if (!args.IsContentChanging || box.FocusState == FocusState.Unfocused)
        {
            box.SetValue(LastTextProperty, text);
            return;
        }

        var (formatted, caret) = CardInput.Reformat(Kind(box), text, lastText, box.SelectionStart);
        box.SetValue(LastTextProperty, formatted);
        if (formatted == text)
            return;
        box.Text = formatted;
        box.SelectionStart = caret;
    }

    private static void Password_PasswordChanging(PasswordBox box, PasswordBoxPasswordChangingEventArgs args)
    {
        if (!args.IsContentChanging || box.FocusState == FocusState.Unfocused)
            return;

        var text = box.Password ?? "";
        var formatted = CardInput.Format(Kind(box), text, typing: true);
        if (formatted != text)
            box.Password = formatted;
    }
}
