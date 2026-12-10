using System;

namespace Erapkey.Core.Services
{
    public enum CardInputKind { None, Number, Expiry, Cvv, Pin }

    /// <summary>
    /// What the user may enter in a card field, whether typed, pasted or dropped. The UI calls <see cref="Reformat"/>
    /// after each change made by the user; the caret stays after the same digit.
    /// </summary>
    public static class CardInput
    {
        public const int MaxCvvDigits = 4;
        public const int MaxPinDigits = 12;

        public static string Format(CardInputKind kind, string text, bool typing) => kind switch
        {
            CardInputKind.Number => CardNumbers.FormatNumberInput(text),
            CardInputKind.Expiry => CardNumbers.FormatExpiryInput(text, typing),
            CardInputKind.Cvv => CardNumbers.OnlyDigits(text, MaxCvvDigits),
            CardInputKind.Pin => CardNumbers.OnlyDigits(text, MaxPinDigits),
            _ => text,
        };

        /// <summary>
        /// The text after the user changed <paramref name="lastText"/> into <paramref name="text"/> with the caret at
        /// <paramref name="caret"/>, and where the caret goes in it.
        /// </summary>
        public static (string Text, int Caret) Reformat(CardInputKind kind, string text, string lastText, int caret)
        {
            text ??= string.Empty;
            var typing = text.Length > (lastText ?? string.Empty).Length;
            var formatted = Format(kind, text, typing);
            if (formatted == text)
                return (text, caret);

            var digitsBeforeCaret = CountDigits(text.AsSpan(0, Math.Clamp(caret, 0, text.Length)));
            return (formatted, CaretAfterDigits(formatted, digitsBeforeCaret));
        }

        private static int CountDigits(ReadOnlySpan<char> text)
        {
            var count = 0;
            foreach (var character in text)
            {
                if (char.IsAsciiDigit(character))
                    count++;
            }
            return count;
        }

        /// <summary>Position after the <paramref name="digits"/>-th digit; the end when that is the last digit.</summary>
        private static int CaretAfterDigits(string text, int digits)
        {
            if (digits >= CountDigits(text))
                return text.Length;

            var seen = 0;
            for (var index = 0; index < text.Length; index++)
            {
                if (seen == digits)
                    return index;
                if (char.IsAsciiDigit(text[index]))
                    seen++;
            }
            return text.Length;
        }
    }
}
