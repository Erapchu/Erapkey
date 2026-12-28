using Erapkey.Core.Services;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Erapkey.Desktop.Helpers
{
    internal static class ImageSourceHelper
    {
        public static byte[] ToBytes(ImageSource imageSource)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create((BitmapSource)imageSource));
            using var imageFileStream = new MemoryStream();
            encoder.Save(imageFileStream);
            return imageFileStream.ToArray();
        }

        /// <summary>The TOTP setup link in a QR picture (see <see cref="TotpQrReader"/>); null when there is none.</summary>
        public static string ReadTotpSetupLink(BitmapSource image)
        {
            var width = image.PixelWidth;
            var height = image.PixelHeight;
            if ((long)width * height > TotpQrReader.MaxPixels)
                return null;

            var bitmap = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            var pixels = new byte[width * 4 * height];
            bitmap.CopyPixels(pixels, width * 4, 0);
            return TotpQrReader.ReadSetupLink(pixels, width, height);
        }

        public static ImageSource ToImageSource(byte[] bytes)
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
    }
}
