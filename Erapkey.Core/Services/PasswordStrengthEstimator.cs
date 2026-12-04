namespace Erapkey.Core.Services
{
    internal enum PasswordStrength
    {
        Empty,
        VeryWeak,
        Weak,
        Fair,
        Strong,
        VeryStrong,
        NotRated
    }

    /// <summary>A local estimate, not a validation policy or a breach check.</summary>
    internal static class PasswordStrengthEstimator
    {
        // Pattern matching can get expensive on large pastes. Do not truncate or alter the saved password.
        private const int MaxEvaluatedLength = 128;

        // zxcvbn's built-in word lists are English-centric. Cover a few common Russian choices too;
        // this is not a comprehensive Russian dictionary or a list of breached passwords.
        private static readonly string[] CommonRussianInputs =
            ["пароль", "парольпароль", "йцукен", "йцукенгшщз", "фывапролдж", "привет", "любовь", "россия", "секрет", "админ"];

        internal static PasswordStrength Evaluate(string password)
        {
            if (string.IsNullOrEmpty(password))
                return PasswordStrength.Empty;

            if (password.Length > MaxEvaluatedLength)
                return PasswordStrength.NotRated;

            if (string.IsNullOrWhiteSpace(password))
                return PasswordStrength.VeryWeak;

            return Zxcvbn.Core.EvaluatePassword(password, CommonRussianInputs).Score switch
            {
                0 => PasswordStrength.VeryWeak,
                1 => PasswordStrength.Weak,
                2 => PasswordStrength.Fair,
                3 => PasswordStrength.Strong,
                4 => PasswordStrength.VeryStrong,
                _ => PasswordStrength.NotRated
            };
        }
    }
}
