using AsyncKeyedLock;
using Erapkey.Core.Authorization.Brokers;
using Erapkey.Core.Authorization.TokenHolders;
using Erapkey.Core.Clouds.Services;
using Erapkey.Core.Helpers;
using Erapkey.Core.Services;
using Erapkey.Core.Sessions;
using Erapkey.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;

namespace Erapkey.NativeBridge;

/// <summary>
/// The container of the iPhone app, the counterpart of the Windows app's AppServices without the Windows parts.
/// Singletons live as long as the bridge session; scoped services live for one unlock (see <see cref="VaultSession"/>).
/// </summary>
internal static class BridgeServices
{
    public static ServiceProvider Build(BridgeConfig config)
    {
        ConfigureDataDirectory(config.DataDirectory);
        Constants.EnsurePaths();

        var services = new ServiceCollection();
        services.AddOptions();
        services.AddHttpClient();
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddProvider(new StandardErrorLoggerProvider());
        });

        services.AddSingleton<IUserDataProtector>(_ => CreateProtector(config.DeviceKey));

        services.Configure<GoogleDriveConfig>(options =>
        {
            options.ClientId = config.Google?.ClientId;
            options.RedirectUri = config.Google?.RedirectUri;
        });
        services.AddTransient<GoogleOAuthProvider>();
        services.AddSingleton<GoogleDriveTokenHolder>();
        services.AddSingleton<GoogleDriveCloudService>();

        services.Configure<YandexDiskConfig>(options =>
        {
            options.ClientId = config.Yandex?.ClientId;
            if (!string.IsNullOrEmpty(config.Yandex?.RedirectUri))
                options.RedirectUri = config.Yandex.RedirectUri;
            options.DeviceId = config.Yandex?.DeviceId;
            options.DeviceName = config.Yandex?.DeviceName;
        });
        services.AddSingleton<YandexOAuthProvider>();
        services.AddSingleton<YandexDiskTokenHolder>();
        services.AddSingleton<YandexDiskCloudService>();

        services.AddTransient<CryptoService>();
        services.AddSingleton<CloudServiceProvider>();
        services.AddSingleton(new AsyncKeyedLocker<string>(o =>
        {
            o.PoolSize = 20;
            o.PoolInitialFill = 1;
        }));
        services.AddScoped<CredentialsCryptoService>();
        services.AddScoped<SyncService>();

        services.AddSingleton(sp => AppSettingsService.Load(out var _));
        services.AddSingleton<AppSettingsService>();

        services.AddSingleton(sp => new VaultSession(sp.GetRequiredService<IServiceScopeFactory>(), Constants.PasswordsFilePath,
            sp.GetRequiredService<ILogger<VaultSession>>()));

        return services.BuildServiceProvider();
    }

    /// <summary>The data folder is process-wide: set it on the first session, and accept only the same one later.</summary>
    private static void ConfigureDataDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new BridgeException(ErrorCodes.InvalidRequest, "The data directory is required.");

        var fullPath = Path.GetFullPath(directory);
        try
        {
            Constants.ConfigureDataDirectory(fullPath);
        }
        catch (InvalidOperationException) when (PathsEqual(Constants.LocalAppDataDirectoryPath, fullPath))
        {
            // A later session of the same process with the same folder.
        }
        catch (InvalidOperationException)
        {
            throw new BridgeException(ErrorCodes.InvalidRequest, "This process already uses another data directory.");
        }
    }

    private static bool PathsEqual(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.Ordinal);

    private static IUserDataProtector CreateProtector(string? deviceKey)
    {
        if (string.IsNullOrEmpty(deviceKey))
            return new UnavailableProtector();

        var key = Convert.FromBase64String(deviceKey);
        try
        {
            return new KeyedUserDataProtector(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Without a device key nothing can be protected: cloud sessions are not kept.</summary>
    private sealed class UnavailableProtector : IUserDataProtector
    {
        public byte[] Protect(byte[] plaintext) => throw new CryptographicException("No device key was given to the bridge.");
        public byte[] Unprotect(byte[] protectedData) => throw new CryptographicException("No device key was given to the bridge.");
    }
}
