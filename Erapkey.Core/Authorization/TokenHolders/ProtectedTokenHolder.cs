using Microsoft.Extensions.Logging;
using Erapkey.Core.Authorization.Responses;
using Erapkey.Core.Services;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Erapkey.Core.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Erapkey.Core.Authorization.TokenHolders
{
    public abstract class ProtectedTokenHolder : ITokenHolder
    {
        private readonly string _tokenPath;
        private readonly IUserDataProtector _protector;
        private readonly ILogger _logger;
        private readonly object _gate = new();
        private OAuthInfo _token;

        protected ProtectedTokenHolder(string tokenPath, IUserDataProtector protector, ILogger logger)
        {
            _tokenPath = tokenPath;
            _protector = protector ?? throw new ArgumentNullException(nameof(protector));
            _logger = logger;
        }

        public OAuthInfo OAuthInfo
        {
            get
            {
                lock (_gate)
                    return _token ??= LoadToken();
            }
        }

        private OAuthInfo LoadToken()
        {
            try
            {
                var encrypted = File.ReadAllBytes(_tokenPath);
                var plaintext = _protector.Unprotect(encrypted);
                try
                {
                    return JsonSerializer.Deserialize(plaintext, CoreJsonContext.Default.OAuthInfo) ?? new OAuthInfo();
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plaintext);
                }
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return new OAuthInfo();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
            {
                _logger.LogWarning(ex, "Unable to load the protected cloud session");
                return new OAuthInfo();
            }
        }

        public Task SetAndSaveToken(OAuthInfo oauthInfo, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                WriteProtectedToken(oauthInfo);
                _token = oauthInfo;
            }

            return Task.CompletedTask;
        }

        public Task RemoveToken()
        {
            lock (_gate)
            {
                File.Delete(_tokenPath);
                _token = new OAuthInfo();
            }

            return Task.CompletedTask;
        }

        private void WriteProtectedToken(OAuthInfo oauthInfo)
        {
            var plaintext = JsonSerializer.SerializeToUtf8Bytes(oauthInfo, CoreJsonContext.Default.OAuthInfo);
            byte[] encrypted;
            try
            {
                encrypted = _protector.Protect(plaintext);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }

            var temporaryPath = $"{_tokenPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllBytes(temporaryPath, encrypted);
                File.Move(temporaryPath, _tokenPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }
    }
}
