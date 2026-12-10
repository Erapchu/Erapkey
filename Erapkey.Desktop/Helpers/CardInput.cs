using Erapkey.Core.Services;
using System.Windows;
using System.Windows.Controls;
using CardFormat = Erapkey.Core.Services.CardInput;

namespace Erapkey.Desktop.Helpers
{
    /// <summary>
    /// Keeps a card field to what the user may enter, whether typed, pasted or dropped:
    /// <c>CardInput.Kind="Number"</c> on a TextBox. The rules are in <see cref="CardFormat"/>.
    /// </summary>
    public static class CardInput
    {
        public static readonly DependencyProperty KindProperty = DependencyProperty.RegisterAttached(
            "Kind", typeof(CardInputKind), typeof(CardInput), new PropertyMetadata(CardInputKind.None, OnKindChanged));

        // The text after the last formatting, to tell typing from deleting.
        private static readonly DependencyProperty LastTextProperty = DependencyProperty.RegisterAttached(
            "LastText", typeof(string), typeof(CardInput), new PropertyMetadata(string.Empty));

        public static CardInputKind GetKind(TextBox box) => (CardInputKind)box.GetValue(KindProperty);

        public static void SetKind(TextBox box, CardInputKind value) => box.SetValue(KindProperty, value);

        private static void OnKindChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is not TextBox box)
                return;

            box.TextChanged -= Box_TextChanged;
            if ((CardInputKind)e.NewValue != CardInputKind.None)
                box.TextChanged += Box_TextChanged;
        }

        private static void Box_TextChanged(object sender, TextChangedEventArgs e)
        {
            var box = (TextBox)sender;
            var text = box.Text ?? string.Empty;
            var lastText = (string)box.GetValue(LastTextProperty);
            if (text == lastText)
                return;

            // Text set from the model (a draft being opened) is left as stored: values saved before
            // these rules, such as an expiry "12/2029", must not be cut. Only the user's input is formatted.
            if (!box.IsKeyboardFocusWithin)
            {
                box.SetValue(LastTextProperty, text);
                return;
            }

            var (formatted, caret) = CardFormat.Reformat(GetKind(box), text, lastText, box.CaretIndex);
            box.SetValue(LastTextProperty, formatted);
            if (formatted == text)
                return;

            box.Text = formatted;
            box.CaretIndex = caret;
        }
    }
}
