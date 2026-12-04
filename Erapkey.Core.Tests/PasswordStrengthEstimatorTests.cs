using Erapkey.Core.Services;
using Xunit;

namespace Erapkey.Core.Tests
{
    public class PasswordStrengthEstimatorTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void EmptyInputHasNoRating(string password)
            => Assert.Equal(PasswordStrength.Empty, PasswordStrengthEstimator.Evaluate(password));

        [Theory]
        [InlineData("         ")]
        [InlineData("password")]
        [InlineData("qwerty123")]
        [InlineData("Пароль123")]
        [InlineData("йцукенгшщз")]
        [InlineData("12345678901234567890")]
        [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
        public void CommonPasswordsAndPatternsDoNotLookStrong(string password)
            => Assert.True(PasswordStrengthEstimator.Evaluate(password) <= PasswordStrength.Weak);

        [Fact]
        public void RandomLookingPasswordScoresHigherThanACommonOne()
            => Assert.True(PasswordStrengthEstimator.Evaluate("M3uzpTqW8n7jYm5LK4bVDg")
                > PasswordStrengthEstimator.Evaluate("password123"));

        [Fact]
        public void OversizedInputDoesNotReceiveAMisleadingRating()
            => Assert.Equal(PasswordStrength.NotRated, PasswordStrengthEstimator.Evaluate(new string('a', 129)));
    }
}
