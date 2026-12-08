using Erapkey.Core.Helpers;
using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Erapkey.Core.Services
{
    /// <summary>Downloads images (favicons, cloud avatars) as encoded bytes; the UI decodes them.</summary>
    public class ImageDownloader
    {
        private static readonly TimeSpan ProfileImageLifetime = TimeSpan.FromDays(7);

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<ImageDownloader> _logger;

        public ImageDownloader(IHttpClientFactory httpClientFactory, ILogger<ImageDownloader> logger)
        {
            _httpClientFactory = httpClientFactory;
            _logger = logger;
        }

        /// <summary>A cloud account picture, cached for a week in the cache folder.</summary>
        public async Task<byte[]> GetProfileImageAsync(string imageUrl, CancellationToken cancellationToken)
        {
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(imageUrl)));
            var directory = Path.Combine(Constants.CacheDirectoryPath, "CloudAvatars");
            var path = Path.Combine(directory, key + ".img");
            try
            {
                if (File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < ProfileImageLifetime)
                    return await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Unable to read the cached cloud avatar");
            }

            var image = await GetImageAsync(imageUrl, cancellationToken).ConfigureAwait(false);
            try
            {
                Directory.CreateDirectory(directory);
                var temporaryPath = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    await File.WriteAllBytesAsync(temporaryPath, image, cancellationToken).ConfigureAwait(false);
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

        /// <summary>The image at <paramref name="imageUrl"/>; throws <see cref="HttpRequestException"/> for an error status.</summary>
        public async Task<byte[]> GetImageAsync(string imageUrl, CancellationToken cancellationToken)
        {
            var client = _httpClientFactory.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, imageUrl);
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
