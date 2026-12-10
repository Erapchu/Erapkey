using Microsoft.Extensions.Options;
using Erapkey.Core.Authorization.Helpers;
using Erapkey.Core.Authorization.Responses;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace Erapkey.Core.Authorization.Brokers
{
    // Setters, not init: the configuration binding source generator skips init-only properties.
    public class YandexDiskConfig
    {
        public string ClientId { get; set; }
        public string ClientSecret { get; set; }
        public string RedirectUri { get; set; } = "http://localhost:17682/";

        /// <summary>Device id for Yandex sessions; null derives it from the machine and user (desktop).</summary>
        public string DeviceId { get; set; }

        /// <summary>Device name shown in the Yandex ID sessions list; null picks one by the OS.</summary>
        public string DeviceName { get; set; }
    }

    public class YandexOAuthProvider : OAuthProvider
    {
        private const string OAuthEndpoint = "https://oauth.yandex.ru";
        private readonly YandexDiskConfig _config;

        public YandexOAuthProvider(IOptions<YandexDiskConfig> options, IHttpClientFactory httpClientFactory)
            : base(httpClientFactory)
        {
            _config = options.Value;
        }

        public override string ClientId => _config.ClientId;
        // Optional: with PKCE Yandex accepts a public client without a secret.
        public override string ClientSecret => _config.ClientSecret;
        protected override string AuthEndpoint => OAuthEndpoint + "/authorize";
        protected override string TokenEndpoint => OAuthEndpoint + "/token";
        protected override string Scopes => "cloud_api:disk.app_folder login:info login:avatar";
        protected override bool RequiresRefreshTokenInResponse => true;
        protected override bool IncludeRedirectUriInTokenRequest => false;

        protected override void FillAuthorizationQuery(NameValueCollection query)
        {
            query["force_confirm"] = "yes";
            query["device_id"] = string.IsNullOrEmpty(_config.DeviceId) ? GetDeviceId() : _config.DeviceId;
            query["device_name"] = string.IsNullOrEmpty(_config.DeviceName) ? GetDeviceName() : _config.DeviceName;
        }

        // Yandex requires an exact match with the redirect URI registered for the application.
        protected override Uri GetRedirectUri() =>
            Uri.TryCreate(_config.RedirectUri, UriKind.Absolute, out var uri) ? uri : null;

        protected override (string Endpoint, Dictionary<string, string> Form)? GetRevokeRequest(OAuthInfo oAuthInfo)
        {
            if (string.IsNullOrEmpty(oAuthInfo.AccessToken))
                return null;

            return (OAuthEndpoint + "/revoke_token",
                new Dictionary<string, string> { ["access_token"] = oAuthInfo.AccessToken });
        }

        private static string GetDeviceId()
        {
            var device = $"Erapkey:{Environment.MachineName}:{GetUserId()}";
            return OAuthHelper.Base64Url(SHA256.HashData(Encoding.UTF8.GetBytes(device)));
        }

        /// <summary>The SID on Windows, as before: Yandex keeps one session per device id.</summary>
        private static string GetUserId()
        {
            if (OperatingSystem.IsWindows())
            {
                using var identity = WindowsIdentity.GetCurrent();
                return identity.User?.Value;
            }

            return Environment.UserName;
        }

        private static string GetDeviceName() =>
            OperatingSystem.IsWindows() ? "Erapkey for Windows"
            : OperatingSystem.IsIOS() ? "Erapkey for iOS"
            : OperatingSystem.IsMacOS() ? "Erapkey for macOS"
            : "Erapkey";
    }
}
