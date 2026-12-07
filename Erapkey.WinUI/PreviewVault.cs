using AsyncKeyedLock;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erapkey.WinUI;

internal sealed class PreviewVault(string directory)
{
    private readonly CredentialsCryptoService _vault = new(NullLogger<CredentialsCryptoService>.Instance,
        new CryptoService(), new AsyncKeyedLocker<string>(), null,
        Path.Combine(directory, "erapkey.dat"), Path.Combine(directory, "Backups"));

    public bool Exists => File.Exists(Path.Combine(directory, "erapkey.dat"));
    public IEnumerable<Credential> Credentials => _vault.Credentials;

    public async Task<CredentialLoadResult> UnlockAsync(string password, bool create)
    {
        Directory.CreateDirectory(directory);
        return await _vault.LoadCredentialsAsync(password, allowCreate: create);
    }

    public async Task SaveAsync(Credential credential, bool edit)
    {
        if (edit) await _vault.EditCredential(credential);
        else await _vault.AddCredential(credential);
    }

    public async Task LockAsync() => await _vault.LockAsync();
}
