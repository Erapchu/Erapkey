using AsyncKeyedLock;
using Erapkey.Core.Clouds.Services;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Erapkey.Core.Sessions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Erapkey.Core.Tests;

/// <summary>The vault of the iPhone app: create, import, unlock and lock through <see cref="VaultSession"/>.</summary>
public sealed class VaultSessionTests : IAsyncDisposable
{
    private const string Password = "correct horse battery staple";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ErapkeyTests", Guid.NewGuid().ToString("N"));
    private readonly ServiceProvider _services;
    private readonly VaultSession _session;

    public VaultSessionTests()
    {
        Directory.CreateDirectory(_root);
        _services = BuildServices(VaultPath, Path.Combine(_root, "Backups"));
        _session = new VaultSession(_services.GetRequiredService<IServiceScopeFactory>(), VaultPath,
            NullLogger<VaultSession>.Instance);
    }

    private string VaultPath => Path.Combine(_root, "erapkey.dat");

    internal static ServiceProvider BuildServices(string vaultPath, string backupsPath)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new AsyncKeyedLocker<string>());
        services.AddTransient<CryptoService>();
        services.AddSingleton<CloudServiceProvider>();
        services.AddScoped(sp => new CredentialsCryptoService(NullLogger<CredentialsCryptoService>.Instance,
            sp.GetRequiredService<CryptoService>(), sp.GetRequiredService<AsyncKeyedLocker<string>>(), null, vaultPath, backupsPath));
        services.AddScoped<SyncService>();
        return services.BuildServiceProvider();
    }

    public async ValueTask DisposeAsync()
    {
        await _session.DisposeAsync();
        await _services.DisposeAsync();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
        try { Directory.Delete(PickedDirectory("picked"), recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task CreateMakesAnEmptyOpenVault()
    {
        Assert.False(_session.VaultExists);

        Assert.Equal(VaultOpenResult.Opened, await _session.CreateAsync(Password));

        Assert.True(_session.VaultExists);
        Assert.True(_session.IsUnlocked);
        Assert.Empty(_session.Vault.Credentials);
    }

    [Fact]
    public async Task CreateRejectsShortPassword()
    {
        Assert.Equal(VaultOpenResult.PasswordTooShort, await _session.CreateAsync("short"));
        Assert.False(_session.VaultExists);
    }

    [Fact]
    public async Task CreateRefusesWhenAVaultExists()
    {
        await _session.CreateAsync(Password);
        await _session.LockAsync();

        Assert.Equal(VaultOpenResult.VaultExists, await _session.CreateAsync("another password"));
    }

    [Fact]
    public async Task UnlockWithoutVaultReportsNoVault() =>
        Assert.Equal(VaultOpenResult.NoVault, await _session.UnlockAsync(Password));

    [Fact]
    public async Task UnlockAfterLockSeesSavedEntries()
    {
        await _session.CreateAsync(Password);
        await _session.Vault.AddCredential(NewLogin("GitHub"));
        await _session.LockAsync();

        Assert.Equal(VaultOpenResult.Opened, await _session.UnlockAsync(Password));

        Assert.Equal("GitHub", Assert.Single(_session.Vault.Credentials).NameField.Value);
    }

    [Fact]
    public async Task WrongPasswordKeepsTheSessionLocked()
    {
        await _session.CreateAsync(Password);
        await _session.LockAsync();

        Assert.Equal(VaultOpenResult.WrongPassword, await _session.UnlockAsync("wrong password!"));

        Assert.False(_session.IsUnlocked);
        Assert.Throws<VaultLockedException>(() => _session.Vault);
    }

    [Fact]
    public async Task LockDropsTheVaultAndRaisesStateChanged()
    {
        await _session.CreateAsync(Password);
        var vault = _session.Vault;
        var changes = 0;
        _session.StateChanged += () => changes++;

        await _session.LockAsync();

        Assert.False(_session.IsUnlocked);
        Assert.True(vault.IsLocked);
        Assert.Null(vault.CopyVaultKey());
        Assert.Equal(1, changes);
        await _session.LockAsync(); // already locked: no error, no event
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task EachUnlockHasItsOwnServices()
    {
        await _session.CreateAsync(Password);
        var first = _session.Vault;
        await _session.LockAsync();
        await _session.UnlockAsync(Password);

        Assert.NotSame(first, _session.Vault);
    }

    [Fact]
    public async Task ImportCopiesTheVaultAndOpensIt()
    {
        var source = await WriteVaultElsewhere("picked", "Mail");

        Assert.Equal(VaultOpenResult.Opened, await _session.ImportAsync(source, Password));

        Assert.True(File.Exists(source));
        Assert.True(_session.VaultExists);
        Assert.Equal("Mail", Assert.Single(_session.Vault.Credentials).NameField.Value);
    }

    [Fact]
    public async Task ImportWithWrongPasswordKeepsNothing()
    {
        var source = await WriteVaultElsewhere("picked", "Mail");

        Assert.Equal(VaultOpenResult.WrongPassword, await _session.ImportAsync(source, "wrong password!"));

        Assert.False(_session.VaultExists);
        Assert.False(_session.IsUnlocked);
        Assert.Empty(Directory.EnumerateFiles(_root));
    }

    [Fact]
    public async Task ImportOfANonVaultFileIsRejected()
    {
        var source = Path.Combine(_root, "notes.txt");
        await File.WriteAllTextAsync(source, "just text");

        Assert.Equal(VaultOpenResult.WrongPassword, await _session.ImportAsync(source, Password));
        Assert.False(_session.VaultExists);
    }

    [Fact]
    public async Task ImportRefusesWhenAVaultExists()
    {
        await _session.CreateAsync(Password);
        var source = await WriteVaultElsewhere("picked", "Mail");

        Assert.Equal(VaultOpenResult.VaultExists, await _session.ImportAsync(source, Password));
    }

    [Fact]
    public async Task UnlockWithKeyOpensTheVault()
    {
        await _session.CreateAsync(Password);
        var key = _session.Vault.CopyVaultKey();
        await _session.LockAsync();

        Assert.Equal(VaultOpenResult.Opened, await _session.UnlockWithKeyAsync(key));
    }

    [Fact]
    public async Task UnlockWithAnotherKeyReportsWrongKey()
    {
        await _session.CreateAsync(Password);
        await _session.LockAsync();

        Assert.Equal(VaultOpenResult.WrongKey, await _session.UnlockWithKeyAsync(new byte[32]));
        Assert.False(_session.IsUnlocked);
    }

    [Fact]
    public async Task ConcurrentLockDuringUnlockEndsLocked()
    {
        await _session.CreateAsync(Password);
        await _session.LockAsync();

        var unlock = _session.UnlockAsync(Password);
        var lockTask = _session.LockAsync();
        await Task.WhenAll(unlock, lockTask);

        // The lock waits for the unlock in progress, then locks it.
        Assert.False(_session.IsUnlocked);
    }

    /// <summary>A vault written by another device, in a folder outside this device's data folder.</summary>
    private async Task<string> WriteVaultElsewhere(string name, params string[] entries)
    {
        var directory = PickedDirectory(name);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "picked.dat");
        await using var services = BuildServices(path, Path.Combine(directory, "Backups"));
        await using var other = new VaultSession(services.GetRequiredService<IServiceScopeFactory>(), path, NullLogger<VaultSession>.Instance);
        Assert.Equal(VaultOpenResult.Opened, await other.CreateAsync(Password));
        foreach (var entry in entries)
            await other.Vault.AddCredential(NewLogin(entry));
        await other.LockAsync();
        return path;
    }

    private string PickedDirectory(string name) => _root + "-picked-" + name;

    private static Credential NewLogin(string name)
    {
        var credential = Credential.CreateNew();
        credential.NameField.Value = name;
        credential.CreationTime = credential.LastModifiedTime = DateTime.UtcNow;
        return credential;
    }
}
