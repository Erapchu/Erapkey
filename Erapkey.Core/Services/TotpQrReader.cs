using System;
using System.Security.Cryptography;
using ZXing;

namespace Erapkey.Core.Services
{
    /// <summary>Reads a TOTP setup link (<c>otpauth://totp/…</c>) from a picture of its QR code.</summary>
    public static class TotpQrReader
    {
        /// <summary>Pictures larger than this are not QR screenshots; decoding them would take too long.</summary>
        public const long MaxPixels = 16_000_000;

        /// <summary>
        /// The setup link in the picture, or null when there is none. <paramref name="bgra"/> holds 32-bit BGRA pixels,
        /// row after row without padding; it is cleared before returning, since it may show a secret.
        /// </summary>
        public static string ReadSetupLink(byte[] bgra, int width, int height)
        {
            try
            {
                if (width <= 0 || height <= 0 || (long)width * height > MaxPixels || bgra.Length < (long)width * height * 4)
                    return null;

                var reader = new BarcodeReaderGeneric
                {
                    AutoRotate = true,
                    Options = { PossibleFormats = [BarcodeFormat.QR_CODE], TryHarder = true, TryInverted = true }
                };
                var source = new RGBLuminanceSource(bgra, width, height, RGBLuminanceSource.BitmapFormat.BGRA32);
                var result = reader.Decode(source)?.Text;
                return result is { Length: <= 4096 } &&
                    result.StartsWith("otpauth://totp/", StringComparison.OrdinalIgnoreCase) &&
                    TotpService.TryParse(result, out _) ? result : null;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bgra);
            }
        }
    }
}
