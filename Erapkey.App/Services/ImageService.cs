using System.Net.Http;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Erapkey.Core.Helpers;

namespace Erapkey.App.Services
{
    /// <summary>Downloads images; the UI decodes them (<see cref="IImageDecoder"/>).</summary>
    public class ImageService
    {
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IImageDecoder _imageDecoder;
        private readonly ILogger<ImageService> _logger;

        public ImageService(IHttpClientFactory httpClientFactory, IImageDecoder imageDecoder, ILogger<ImageService> logger)
        {
            _httpClientFactory = httpClientFactory;
            _imageDecoder = imageDecoder;
            _logger = logger;
        }

        /// <summary>The picture of a cloud account, kept for a week in the cache folder. Returns an image of the UI.</summary>
        public async Task<object> GetProfileImageAsync(string imageUrl, CancellationToken cancellationToken)
        {
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(imageUrl)));
            var directory = Path.Combine(Constants.CacheDirectoryPath, "CloudAvatars");
            var path = Path.Combine(directory, key + ".png");

            try
            {
                if (File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < TimeSpan.FromDays(7))
                {
                    var cached = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
                    return _imageDecoder.Decode(cached);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Unable to read the cached cloud avatar");
            }

            var bytes = await GetBytesAsync(imageUrl, cancellationToken).ConfigureAwait(false);
            var image = _imageDecoder.Decode(bytes);
            try
            {
                Directory.CreateDirectory(directory);
                var temporaryPath = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    await File.WriteAllBytesAsync(temporaryPath, bytes, cancellationToken).ConfigureAwait(false);
                    File.Move(temporaryPath, path, overwrite: true);
                }
                finally
                {
                    File.Delete(temporaryPath);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Unable to cache the cloud avatar");
            }

            return image;
        }

        /// <summary>Downloads <paramref name="imageUrl"/>; throws <see cref="HttpRequestException"/> for an error status.</summary>
        public async Task<byte[]> GetBytesAsync(string imageUrl, CancellationToken cancellationToken)
        {
            var client = _httpClientFactory.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, imageUrl);
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
