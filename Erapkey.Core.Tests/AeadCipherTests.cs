using Erapkey.Core.Services;
using System;
using System.Security.Cryptography;
using Xunit;

namespace Erapkey.Core.Tests
{
    /// <summary>The managed AES-GCM (browser WebAssembly) and <see cref="AesGcm"/> must write and read the same bytes.</summary>
    public class AeadCipherTests
    {
        public static TheoryData<int> Lengths => [0, 1, 15, 16, 17, 1000, 100_000];

        [Theory]
        [MemberData(nameof(Lengths))]
        public void ManagedEncryption_MatchesAesGcm(int length)
        {
            var (key, nonce, plaintext, aad) = Inputs(length);
            var expected = new byte[length];
            var expectedTag = new byte[AeadCipher.TagSize];
            using (var aes = new AesGcm(key, AeadCipher.TagSize))
                aes.Encrypt(nonce, plaintext, expected, expectedTag, aad);

            var actual = new byte[length];
            var actualTag = new byte[AeadCipher.TagSize];
            AeadCipher.EncryptManaged(key, nonce, plaintext, actual, actualTag, aad);

            Assert.Equal(expected, actual);
            Assert.Equal(expectedTag, actualTag);
        }

        [Theory]
        [MemberData(nameof(Lengths))]
        public void ManagedDecryption_ReadsAesGcm(int length)
        {
            var (key, nonce, plaintext, aad) = Inputs(length);
            var ciphertext = new byte[length];
            var tag = new byte[AeadCipher.TagSize];
            using (var aes = new AesGcm(key, AeadCipher.TagSize))
                aes.Encrypt(nonce, plaintext, ciphertext, tag, aad);

            var decrypted = new byte[length];
            AeadCipher.DecryptManaged(key, nonce, ciphertext, tag, decrypted, aad);

            Assert.Equal(plaintext, decrypted);
        }

        [Fact]
        public void ManagedDecryption_RejectsTamperedData_AndLeavesNoPlaintext()
        {
            var (key, nonce, plaintext, aad) = Inputs(64);
            var ciphertext = new byte[plaintext.Length];
            var tag = new byte[AeadCipher.TagSize];
            AeadCipher.EncryptManaged(key, nonce, plaintext, ciphertext, tag, aad);
            ciphertext[10] ^= 1;

            var decrypted = new byte[plaintext.Length];
            Assert.ThrowsAny<CryptographicException>(() => AeadCipher.DecryptManaged(key, nonce, ciphertext, tag, decrypted, aad));
            Assert.All(decrypted, b => Assert.Equal(0, b));
        }

        [Fact]
        public void ManagedDecryption_RejectsOtherAssociatedData()
        {
            var (key, nonce, plaintext, aad) = Inputs(64);
            var ciphertext = new byte[plaintext.Length];
            var tag = new byte[AeadCipher.TagSize];
            AeadCipher.EncryptManaged(key, nonce, plaintext, ciphertext, tag, aad);
            aad[0] ^= 1;

            Assert.ThrowsAny<CryptographicException>(() =>
                AeadCipher.DecryptManaged(key, nonce, ciphertext, tag, new byte[plaintext.Length], aad));
        }

        private static (byte[] Key, byte[] Nonce, byte[] Plaintext, byte[] Aad) Inputs(int length) =>
            (RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(12),
             RandomNumberGenerator.GetBytes(length), RandomNumberGenerator.GetBytes(50));
    }
}
