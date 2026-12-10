using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;
using System;
using System.Security.Cryptography;

namespace Erapkey.Core.Services
{
    /// <summary>
    /// AES-256-GCM with a 16-byte tag. Uses <see cref="AesGcm"/> where the platform has it and the managed BouncyCastle
    /// implementation where it does not (browser WebAssembly). Both produce the same bytes.
    /// </summary>
    internal static class AeadCipher
    {
        public const int TagSize = 16;

        public static void Encrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext,
            Span<byte> ciphertext, Span<byte> tag, ReadOnlySpan<byte> associatedData)
        {
            if (AesGcm.IsSupported)
            {
                using var aes = new AesGcm(key, TagSize);
                aes.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);
            }
            else
            {
                EncryptManaged(key, nonce, plaintext, ciphertext, tag, associatedData);
            }
        }

        /// <summary>Throws <see cref="CryptographicException"/> when the tag does not match.</summary>
        public static void Decrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertext,
            ReadOnlySpan<byte> tag, Span<byte> plaintext, ReadOnlySpan<byte> associatedData)
        {
            if (AesGcm.IsSupported)
            {
                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);
            }
            else
            {
                DecryptManaged(key, nonce, ciphertext, tag, plaintext, associatedData);
            }
        }

        internal static void EncryptManaged(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext,
            Span<byte> ciphertext, Span<byte> tag, ReadOnlySpan<byte> associatedData)
        {
            if (ciphertext.Length != plaintext.Length || tag.Length != TagSize)
                throw new ArgumentException("The ciphertext must be as long as the plaintext and the tag 16 bytes.");

            var cipher = CreateCipher(true, key, nonce, associatedData);
            var output = new byte[plaintext.Length + TagSize];
            try
            {
                var written = cipher.ProcessBytes(plaintext, output);
                written += cipher.DoFinal(output.AsSpan(written));
                output.AsSpan(0, plaintext.Length).CopyTo(ciphertext);
                output.AsSpan(plaintext.Length, TagSize).CopyTo(tag);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(output);
            }
        }

        internal static void DecryptManaged(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertext,
            ReadOnlySpan<byte> tag, Span<byte> plaintext, ReadOnlySpan<byte> associatedData)
        {
            if (plaintext.Length != ciphertext.Length || tag.Length != TagSize)
                throw new ArgumentException("The plaintext must be as long as the ciphertext and the tag 16 bytes.");

            var cipher = CreateCipher(false, key, nonce, associatedData);
            var input = new byte[ciphertext.Length + TagSize];
            ciphertext.CopyTo(input);
            tag.CopyTo(input.AsSpan(ciphertext.Length));
            // BouncyCastle writes plaintext before it checks the tag, so it goes to a buffer that is copied out only after the check.
            var output = new byte[ciphertext.Length];
            try
            {
                var written = cipher.ProcessBytes(input, output);
                cipher.DoFinal(output.AsSpan(written));
                output.CopyTo(plaintext);
            }
            catch (InvalidCipherTextException ex)
            {
                plaintext.Clear();
                throw new AuthenticationTagMismatchException(ex.Message, ex);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(output);
            }
        }

        private static GcmBlockCipher CreateCipher(bool forEncryption, ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce,
            ReadOnlySpan<byte> associatedData)
        {
            var cipher = new GcmBlockCipher(AesUtilities.CreateEngine());
            cipher.Init(forEncryption, new AeadParameters(new KeyParameter(key), TagSize * 8, nonce.ToArray(), associatedData.ToArray()));
            return cipher;
        }
    }
}
