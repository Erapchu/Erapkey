using System;
using System.Security.Cryptography;

namespace Erapkey.Core.Services
{
    /// <summary>
    /// AES-GCM with a 32-byte device key kept by the host, for platforms without DPAPI. The iPhone app keeps the key in
    /// the Keychain as a this-device-only item, so the protected files cannot be read after a restore onto another phone.
    /// </summary>
    /// <remarks>Layout: version (1 byte) | nonce (12) | ciphertext | tag (16).</remarks>
    public sealed class KeyedUserDataProtector : IUserDataProtector, IDisposable
    {
        private const byte Version = 1;
        private const int KeySize = 32;
        private const int NonceSize = 12;
        private const int TagSize = 16;
        private const int HeaderSize = 1 + NonceSize;

        private readonly byte[] _key;
        private bool _disposed;

        /// <param name="deviceKey">The key; copied, so the caller may zero its own buffer.</param>
        public KeyedUserDataProtector(ReadOnlySpan<byte> deviceKey)
        {
            if (deviceKey.Length != KeySize)
                throw new ArgumentException($"The device key must be {KeySize} bytes.", nameof(deviceKey));
            _key = deviceKey.ToArray();
        }

        public byte[] Protect(byte[] plaintext)
        {
            ArgumentNullException.ThrowIfNull(plaintext);
            ObjectDisposedException.ThrowIf(_disposed, this);

            var result = new byte[HeaderSize + plaintext.Length + TagSize];
            result[0] = Version;
            var nonce = result.AsSpan(1, NonceSize);
            RandomNumberGenerator.Fill(nonce);
            using var aes = new AesGcm(_key, TagSize);
            aes.Encrypt(nonce, plaintext, result.AsSpan(HeaderSize, plaintext.Length),
                result.AsSpan(HeaderSize + plaintext.Length, TagSize), associatedData: result.AsSpan(0, 1));
            return result;
        }

        public byte[] Unprotect(byte[] protectedData)
        {
            ArgumentNullException.ThrowIfNull(protectedData);
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (protectedData.Length < HeaderSize + TagSize || protectedData[0] != Version)
                throw new CryptographicException("The protected data has an unknown format.");

            var cipherLength = protectedData.Length - HeaderSize - TagSize;
            var plaintext = new byte[cipherLength];
            using var aes = new AesGcm(_key, TagSize);
            try
            {
                aes.Decrypt(protectedData.AsSpan(1, NonceSize), protectedData.AsSpan(HeaderSize, cipherLength),
                    protectedData.AsSpan(HeaderSize + cipherLength, TagSize), plaintext, associatedData: protectedData.AsSpan(0, 1));
            }
            catch (AuthenticationTagMismatchException ex)
            {
                CryptographicOperations.ZeroMemory(plaintext);
                throw new CryptographicException("The protected data was written with another key or is damaged.", ex);
            }
            return plaintext;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            CryptographicOperations.ZeroMemory(_key);
        }
    }
}
