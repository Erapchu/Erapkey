using Microsoft.JSInterop;

// This is the interop wrapper itself: its callers decide what a failed call means.
#pragma warning disable BL0016

namespace Erapkey.Web.Services;

/// <summary>
/// What Erapkey Web keeps in the browser (wwwroot/js/erapkey.js): small values in localStorage and sessionStorage,
/// files in IndexedDB. Keys are prefixed with "erapkey." there, since the origin is shared with the rest of the site.
/// </summary>
public sealed class BrowserStorage(IJSRuntime js)
{
    // WebAssembly runs in the page, so the small calls can be synchronous.
    private IJSInProcessRuntime Sync => (IJSInProcessRuntime)js;

    public string? Get(string key) => Sync.Invoke<string?>("erapkey.get", key);
    public void Set(string key, string value) => Sync.InvokeVoid("erapkey.set", key, value);
    public void Remove(string key) => Sync.InvokeVoid("erapkey.remove", key);

    public string? SessionGet(string key) => Sync.Invoke<string?>("erapkey.sessionGet", key);
    public void SessionSet(string key, string value) => Sync.InvokeVoid("erapkey.sessionSet", key, value);
    public void SessionRemove(string key) => Sync.InvokeVoid("erapkey.sessionRemove", key);

    public ValueTask<byte[]?> ReadFileAsync(string key) => js.InvokeAsync<byte[]?>("erapkey.readFile", key);
    public ValueTask WriteFileAsync(string key, byte[] bytes) => js.InvokeVoidAsync("erapkey.writeFile", key, bytes);

    /// <summary>Seconds since the last key press, touch, click or scroll in the page.</summary>
    public double IdleSeconds() => Sync.Invoke<double>("erapkey.idleSeconds");

    public bool IsOnline() => Sync.Invoke<bool>("erapkey.isOnline");

    public ValueTask CopyAsync(string text) => js.InvokeVoidAsync("erapkey.copy", text);

    public ValueTask ForgetDeviceAsync() => js.InvokeVoidAsync("erapkey.forgetDevice");

    /// <summary>A random id of this browser for the Yandex ID sessions list, created on first use.</summary>
    public string GetOrCreateDeviceId()
    {
        var id = Get("deviceId");
        if (string.IsNullOrEmpty(id))
        {
            id = Guid.NewGuid().ToString("N");
            Set("deviceId", id);
        }
        return id;
    }
}
