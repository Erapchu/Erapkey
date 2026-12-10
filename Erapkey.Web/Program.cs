using Erapkey.Core.Authorization.Brokers;
using Erapkey.Core.Clouds.Services;
using Erapkey.Core.Services;
using Erapkey.Web;
using Erapkey.Web.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.FluentUI.AspNetCore.Components;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddFluentUIComponents();

// Request logging would print the signed download links of the vault to the console.
builder.Services.AddHttpClient(nameof(OAuthProvider)).RemoveAllLoggers();
builder.Services.AddHttpClient(YandexDiskCloudService.HttpClientName).RemoveAllLoggers();

builder.Services.AddSingleton<BrowserStorage>();
// Read by key, not Bind: the reflection-based binder loses the properties to trimming in the published build.
var yandexClientId = builder.Configuration["Yandex:ClientId"];
builder.Services.AddOptions<YandexDiskConfig>()
    .Configure<BrowserStorage>((config, storage) =>
    {
        config.ClientId = yandexClientId;
        config.DeviceId = storage.GetOrCreateDeviceId();
        config.DeviceName = "Erapkey Web";
    });
builder.Services.AddSingleton<YandexOAuthProvider>();
builder.Services.AddSingleton<WebTokenHolder>();
builder.Services.AddSingleton(services => new YandexDiskCloudService(
    services.GetRequiredService<YandexOAuthProvider>(),
    services.GetRequiredService<WebTokenHolder>(),
    services.GetRequiredService<IHttpClientFactory>()));
builder.Services.AddSingleton<YandexSignIn>();
builder.Services.AddSingleton<CryptoService>();
builder.Services.AddSingleton<VaultSession>();
builder.Services.AddSingleton<Notifier>();

await builder.Build().RunAsync();
