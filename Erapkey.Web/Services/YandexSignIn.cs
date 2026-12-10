using Erapkey.Core.Authorization.Brokers;
using Erapkey.Core.Authorization.Helpers;
using Microsoft.AspNetCore.Components;
using System.Web;

namespace Erapkey.Web.Services;

/// <summary>
/// Yandex ID sign-in by redirect: the authorization code flow with PKCE, returning to the application's own address.
/// The address must be registered as a redirect URI of the Yandex OAuth application (see README).
/// </summary>
public sealed class YandexSignIn(YandexOAuthProvider provider, WebTokenHolder tokens, BrowserStorage storage,
    NavigationManager navigation)
{
    private const string StateKey = "oauth.state";
    private const string VerifierKey = "oauth.verifier";

    public bool IsConfigured => provider.IsConfigured;

    /// <summary>The redirect URI: the application's base address, e.g. https://erapchu.github.io/erapkey/app/.</summary>
    public Uri RedirectUri => new(navigation.BaseUri);

    /// <summary>Leaves the page for Yandex ID; it comes back to <see cref="RedirectUri"/> with a code.</summary>
    public void Start()
    {
        var state = OAuthHelper.CreateRandomUrlToken();
        var verifier = OAuthHelper.CreateRandomUrlToken();
        storage.SessionSet(StateKey, state);
        storage.SessionSet(VerifierKey, verifier);
        navigation.NavigateTo(provider.BuildAuthorizationUri(RedirectUri, state, verifier).AbsoluteUri, forceLoad: true);
    }

    /// <summary>
    /// Finishes a sign-in when the page was opened by the Yandex redirect: false when it was not.
    /// Throws when Yandex reports an error or the response does not belong to a sign-in started here.
    /// </summary>
    public async Task<bool> TryCompleteAsync(CancellationToken cancellationToken)
    {
        var uri = new Uri(navigation.Uri);
        var query = HttpUtility.ParseQueryString(uri.Query);
        var code = query["code"];
        var error = query["error"];
        if (code is null && error is null)
            return false;

        var expectedState = storage.SessionGet(StateKey);
        var verifier = storage.SessionGet(VerifierKey);
        storage.SessionRemove(StateKey);
        storage.SessionRemove(VerifierKey);
        // Drop the code from the address bar and the history.
        navigation.NavigateTo(navigation.BaseUri, replace: true);

        if (error is not null)
            throw new InvalidOperationException(error == "access_denied"
                ? "Вход в Яндекс отменён."
                : $"Яндекс не выполнил вход: {query["error_description"] ?? error}.");

        if (string.IsNullOrEmpty(expectedState) || !string.Equals(query["state"], expectedState, StringComparison.Ordinal)
            || string.IsNullOrEmpty(verifier))
            throw new InvalidOperationException("Ответ Яндекса не относится к входу, начатому на этой странице. Войдите ещё раз.");

        var token = await provider.ExchangeCodeAsync(code!, verifier, RedirectUri, cancellationToken);
        await tokens.SetAndSaveToken(token, cancellationToken);
        return true;
    }
}
