using Erapkey.Core.Authorization.Brokers;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Xunit;

namespace Erapkey.Core.Tests;

public class OAuthTwoStepTests
{
    private const string YandexRedirect = "erapkey://oauth/yandex";
    private const string GoogleRedirect = "com.googleusercontent.apps.123:/oauth2redirect";

    [Fact]
    public void BeginAuthorizationBuildsPkceRequest()
    {
        var provider = Yandex(new StubHttp());

        var request = provider.BeginAuthorization();
        var query = HttpUtility.ParseQueryString(request.AuthorizationUri.Query);

        Assert.Equal("https", request.AuthorizationUri.Scheme);
        Assert.Equal("oauth.yandex.ru", request.AuthorizationUri.Host);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("yandex-client", query["client_id"]);
        Assert.Equal(YandexRedirect, query["redirect_uri"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal(Challenge(request), query["code_challenge"]);
        Assert.False(string.IsNullOrEmpty(query["state"]));
        Assert.Equal("iphone-1", query["device_id"]);
        Assert.Equal("erapkey", request.CallbackScheme);
    }

    [Fact]
    public void EachBeginUsesNewStateAndVerifier()
    {
        var provider = Yandex(new StubHttp());

        var first = provider.BeginAuthorization();
        var second = provider.BeginAuthorization();

        Assert.NotEqual(State(first), State(second));
        Assert.NotEqual(Challenge(first), Challenge(second));
    }

    [Fact]
    public async Task CompleteExchangesTheCodeWithTheVerifier()
    {
        var http = new StubHttp();
        var provider = Yandex(http);
        var request = provider.BeginAuthorization();

        var token = await provider.CompleteAuthorizationAsync(request,
            new Uri($"{YandexRedirect}?code=the-code&state={State(request)}"), CancellationToken.None);

        Assert.Equal("access", token.AccessToken);
        Assert.Equal("refresh", token.RefreshToken);
        Assert.Equal("yandex-client", token.ClientId);
        var form = Assert.Single(http.Forms);
        Assert.Equal("authorization_code", form["grant_type"]);
        Assert.Equal("the-code", form["code"]);
        Assert.Equal(Challenge(request), Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]))));
        Assert.False(form.ContainsKey("redirect_uri")); // Yandex does not repeat it
    }

    [Fact]
    public async Task StateMismatchIsRejectedWithoutTokenRequest()
    {
        var http = new StubHttp();
        var provider = Yandex(http);
        var request = provider.BeginAuthorization();

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.CompleteAuthorizationAsync(request,
            new Uri($"{YandexRedirect}?code=the-code&state=forged"), CancellationToken.None));
        Assert.Empty(http.Forms);
    }

    [Fact]
    public async Task CallbackToAnotherAddressIsRejected()
    {
        var http = new StubHttp();
        var provider = Yandex(http);
        var request = provider.BeginAuthorization();

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.CompleteAuthorizationAsync(request,
            new Uri($"erapkey://oauth/google?code=the-code&state={State(request)}"), CancellationToken.None));
        Assert.Empty(http.Forms);
    }

    [Fact]
    public async Task DeclinedAuthorizationIsReported()
    {
        var http = new StubHttp();
        var provider = Yandex(http);
        var request = provider.BeginAuthorization();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => provider.CompleteAuthorizationAsync(request,
            new Uri($"{YandexRedirect}?error=access_denied&state={State(request)}"), CancellationToken.None));
        Assert.Contains("access_denied", error.Message);
        Assert.Empty(http.Forms);
    }

    [Fact]
    public async Task GoogleIosClientWorksWithoutSecretAndRepeatsRedirect()
    {
        var http = new StubHttp();
        var provider = new GoogleOAuthProvider(Options.Create(new GoogleDriveConfig
        {
            ClientId = "google-ios",
            RedirectUri = GoogleRedirect
        }), http);

        Assert.True(provider.IsConfigured);
        var request = provider.BeginAuthorization();
        Assert.Equal("com.googleusercontent.apps.123", request.CallbackScheme);

        await provider.CompleteAuthorizationAsync(request,
            new Uri($"{GoogleRedirect}?code=g-code&state={State(request)}&scope=x"), CancellationToken.None);

        var form = Assert.Single(http.Forms);
        Assert.Equal(GoogleRedirect, form["redirect_uri"]);
        Assert.False(form.ContainsKey("client_secret"));
    }

    [Fact]
    public void GoogleDesktopClientStillNeedsSecret()
    {
        var provider = new GoogleOAuthProvider(Options.Create(new GoogleDriveConfig { ClientId = "desktop" }), new StubHttp());

        Assert.False(provider.IsConfigured);
    }

    private static YandexOAuthProvider Yandex(StubHttp http) => new(Options.Create(new YandexDiskConfig
    {
        ClientId = "yandex-client",
        RedirectUri = YandexRedirect,
        DeviceId = "iphone-1",
        DeviceName = "Erapkey for iOS"
    }), http);

    private static string State(OAuthAuthorizationRequest request) =>
        HttpUtility.ParseQueryString(request.AuthorizationUri.Query)["state"];

    private static string Challenge(OAuthAuthorizationRequest request) =>
        HttpUtility.ParseQueryString(request.AuthorizationUri.Query)["code_challenge"];

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class StubHttp : HttpMessageHandler, IHttpClientFactory
    {
        public List<Dictionary<string, string>> Forms { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            var parsed = HttpUtility.ParseQueryString(body);
            Forms.Add(parsed.AllKeys.ToDictionary(k => k!, k => parsed[k]!));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"access_token\":\"access\",\"refresh_token\":\"refresh\",\"expires_in\":3600,\"token_type\":\"bearer\"}",
                    Encoding.UTF8, "application/json")
            };
        }
    }
}
