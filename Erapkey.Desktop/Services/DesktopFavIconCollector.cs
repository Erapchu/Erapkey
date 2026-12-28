using Erapkey.Core.Services;
using Erapkey.Desktop.Helpers;
using Microsoft.Extensions.Logging;
using System;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace Erapkey.Desktop.Services
{
    public interface IFavIconCollector
    {
        void ScheduleGetImage(string imageUrlString, Action<ImageSource> setPropertyAction);
    }

    /// <summary>The favicons of <see cref="FavIconCollector"/> as frozen WPF images, decoded once per downloaded image.</summary>
    internal sealed class DesktopFavIconCollector : IFavIconCollector
    {
        private readonly FavIconCollector _collector;
        private readonly ILogger<DesktopFavIconCollector> _logger;
        private readonly ConditionalWeakTable<byte[], ImageSource> _decoded = new();

        public DesktopFavIconCollector(FavIconCollector collector, ILogger<DesktopFavIconCollector> logger)
        {
            _collector = collector;
            _logger = logger;
        }

        public void ScheduleGetImage(string imageUrlString, Action<ImageSource> setPropertyAction)
        {
            if (setPropertyAction is null)
                return;

            _collector.ScheduleGetImage(imageUrlString, bytes => setPropertyAction(Decode(bytes)));
        }

        private ImageSource Decode(byte[] bytes)
        {
            if (bytes is null)
                return null;

            try
            {
                return _decoded.GetValue(bytes, ImageSourceHelper.ToImageSource);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Unable to decode a favicon");
                return null;
            }
        }
    }
}
