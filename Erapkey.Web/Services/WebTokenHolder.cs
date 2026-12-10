using Erapkey.Core.Authorization.Responses;
using Erapkey.Core.Authorization.TokenHolders;
using Erapkey.Core.Serialization;
using System.Text.Json;

namespace Erapkey.Web.Services;

/// <summary>
/// The Yandex session in localStorage. The browser has no DPAPI or keychain, so the token is stored as is;
/// "Forget this device" removes it.
/// </summary>
public sealed class WebTokenHolder(BrowserStorage storage) : ITokenHolder
{
    private const string Key = "yandex.token";
    private OAuthInfo? _token;

    public OAuthInfo OAuthInfo => _token ??= Load();

    public bool HasSession => !string.IsNullOrEmpty(OAuthInfo.RefreshToken);

    public Task SetAndSaveToken(OAuthInfo oauthInfo, CancellationToken cancellationToken)
    {
        _token = oauthInfo;
        storage.Set(Key, JsonSerializer.Serialize(oauthInfo, CoreJsonContext.Default.OAuthInfo));
        return Task.CompletedTask;
    }

    public Task RemoveToken()
    {
        _token = new OAuthInfo();
        storage.Remove(Key);
        return Task.CompletedTask;
    }

    private OAuthInfo Load()
    {
        var json = storage.Get(Key);
        if (string.IsNullOrEmpty(json))
            return new OAuthInfo();

        try
        {
            return JsonSerializer.Deserialize(json, CoreJsonContext.Default.OAuthInfo) ?? new OAuthInfo();
        }
        catch (JsonException)
        {
            return new OAuthInfo();
        }
    }
}
