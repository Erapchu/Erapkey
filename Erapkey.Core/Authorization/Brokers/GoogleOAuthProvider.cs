using Microsoft.Extensions.Options;
using Erapkey.Core.Authorization.Helpers;
using Erapkey.Core.Authorization.Responses;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Net.Http;

namespace Erapkey.Core.Authorization.Brokers
{
    // Setters, not init: the configuration binding source generator skips init-only properties.
    public class GoogleDriveConfig
    {
        public string ClientId { get; set; }
        public string ClientSecret { get; set; }

        /// <summary>
        /// The redirect of a Google iOS client (<c>com.googleusercontent.apps.&lt;id&gt;:/oauth2redirect</c>). Set only by the
        /// iPhone app: such clients have no secret. Null on desktop, which uses a loopback port and needs the secret.
        /// </summary>
        public string RedirectUri { get; set; }
    }

    public class GoogleOAuthProvider : OAuthProvider
    {
        private readonly GoogleDriveConfig _config;

        public GoogleOAuthProvider(IOptions<GoogleDriveConfig> options, IHttpClientFactory httpClientFactory)
            : base(httpClientFactory)
        {
            _config = options.Value;
        }

        public override string ClientId => _config.ClientId;
        public override string ClientSecret => _config.ClientSecret;
        protected override string AuthEndpoint => "https://accounts.google.com/o/oauth2/v2/auth";
        protected override string TokenEndpoint => "https://oauth2.googleapis.com/token";
        protected override string Scopes => "https://www.googleapis.com/auth/drive.file https://www.googleapis.com/auth/userinfo.profile";

        private bool IsMobileClient => !string.IsNullOrWhiteSpace(_config.RedirectUri);

        // Google "Desktop app" clients still require the (non-confidential) secret in token requests; iOS clients have none.
        protected override bool RequiresClientSecret => !IsMobileClient;

        protected override void FillAuthorizationQuery(NameValueCollection query)
        {
            query["access_type"] = "offline";
            // Ask Google for a fresh refresh token even if the user already granted access.
            query["prompt"] = "consent";
            query["include_granted_scopes"] = "true";
        }

        // Google accepts any loopback port for desktop clients.
        protected override Uri GetRedirectUri() => IsMobileClient
            ? Uri.TryCreate(_config.RedirectUri, UriKind.Absolute, out var uri) ? uri : null
            : new($"http://localhost:{OAuthHelper.GetRandomUnusedPort()}/");

        protected override (string Endpoint, Dictionary<string, string> Form)? GetRevokeRequest(OAuthInfo oAuthInfo)
        {
            // Revoking the refresh token also revokes the access tokens issued for it.
            var token = string.IsNullOrEmpty(oAuthInfo.RefreshToken) ? oAuthInfo.AccessToken : oAuthInfo.RefreshToken;
            if (string.IsNullOrEmpty(token))
                return null;

            return ("https://oauth2.googleapis.com/revoke", new Dictionary<string, string> { ["token"] = token });
        }
    }
}
