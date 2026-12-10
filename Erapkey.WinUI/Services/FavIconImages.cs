using Erapkey.Core.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage.Streams;

namespace Erapkey.WinUI.Services;

/// <summary>
/// Site icons for logins: <see cref="FavIconCollector"/> downloads and caches the bytes on its worker,
/// this decodes them on the UI thread, once per downloaded image.
/// </summary>
public static class FavIconImages
{
    /// <summary>The last image of each site and the bytes it was decoded from.</summary>
    private static readonly Dictionary<string, (byte[] Bytes, ImageSource? Image)> Decoded = new(StringComparer.OrdinalIgnoreCase);
    private static FavIconCollector? _collector;
    private static DispatcherQueue? _dispatcher;

    /// <summary>Called once the services are built, on the UI thread.</summary>
    public static void Initialize(FavIconCollector collector)
    {
        _collector = collector;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
    }

    /// <summary>Calls <paramref name="set"/> on the UI thread with the icon of <paramref name="domain"/>, if it has one.</summary>
    public static void Request(string domain, Action<ImageSource> set)
    {
        if (Decoded.TryGetValue(domain, out var known))
        {
            if (known.Image is not null)
                set(known.Image);
            return;
        }

        if (_collector is not { } collector || _dispatcher is not { } dispatcher)
            return;

        collector.ScheduleGetImage("https://" + domain, bytes =>
        {
            // The collector can answer twice: first from its database (nothing yet for a new site, or an old icon),
            // then with the download. Only images are kept, so the download is not lost behind an empty first answer.
            if (bytes is not { Length: > 0 })
                return;

            dispatcher.TryEnqueue(async () =>
            {
                if (!Decoded.TryGetValue(domain, out var decoded) || !ReferenceEquals(decoded.Bytes, bytes))
                {
                    decoded = (bytes, await ImageBytes.DecodeAsync(bytes, 32));
                    Decoded[domain] = decoded;
                }
                if (decoded.Image is not null)
                    set(decoded.Image);
            });
        });
    }
}

/// <summary>Decodes downloaded image bytes (a favicon, a cloud profile picture) for WinUI.</summary>
public static class ImageBytes
{
    /// <summary>The image, decoded at <paramref name="width"/> pixels; null when the bytes are not an image WinUI can show.</summary>
    public static async Task<ImageSource?> DecodeAsync(byte[]? bytes, int width)
    {
        if (bytes is not { Length: > 0 })
            return null;

        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            var image = new BitmapImage { DecodePixelWidth = width };
            await image.SetSourceAsync(stream);
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
