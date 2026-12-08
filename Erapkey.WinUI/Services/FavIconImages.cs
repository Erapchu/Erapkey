using Erapkey.Core.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage.Streams;

namespace Erapkey.WinUI.Services;

/// <summary>
/// Site icons for logins: <see cref="FavIconCollector"/> downloads and caches the bytes on its worker,
/// this decodes them on the UI thread, once per site.
/// </summary>
public static class FavIconImages
{
    private static readonly Dictionary<string, ImageSource?> Decoded = new(StringComparer.OrdinalIgnoreCase);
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
            if (known is not null)
                set(known);
            return;
        }

        if (_collector is not { } collector || _dispatcher is not { } dispatcher)
            return;

        collector.ScheduleGetImage("https://" + domain, bytes =>
            dispatcher.TryEnqueue(async () =>
            {
                if (!Decoded.TryGetValue(domain, out var image))
                {
                    image = await DecodeAsync(bytes);
                    Decoded[domain] = image;
                }
                if (image is not null)
                    set(image);
            }));
    }

    private static async Task<ImageSource?> DecodeAsync(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 })
            return null;

        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            var image = new BitmapImage { DecodePixelWidth = 32 };
            await image.SetSourceAsync(stream);
            return image;
        }
        catch (Exception)
        {
            // Not an image WinUI can show: the glyph stays.
            return null;
        }
    }
}
