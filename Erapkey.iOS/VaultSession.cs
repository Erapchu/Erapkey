using AsyncKeyedLock;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erapkey.iOS;

internal sealed record EntrySummary(Guid Id, CredentialType Type, string Title, string Subtitle);

internal sealed class VaultSession
{
    private readonly string _file;
    private readonly CredentialsCryptoService _vault;
    private const int MaxImportBytes = 16 * 1024 * 1024;

    internal VaultSession(string folder)
    {
        Directory.CreateDirectory(folder);
        _file = Path.Combine(folder, "erapkey.dat");
        _vault = new CredentialsCryptoService(
            NullLogger<CredentialsCryptoService>.Instance, new CryptoService(),
            new AsyncKeyedLocker<string>(), null, _file, Path.Combine(folder, "backups"));
    }

    internal bool HasFile => File.Exists(_file);
    internal string FilePath => _file;

    // Always copy from Files and leave the source untouched. Don't overwrite a previous import.
    internal void ImportCopy(string source)
    {
        var temporary = _file + "." + Guid.NewGuid().ToString("N") + ".import";
        try
        {
            using (var input = File.OpenRead(source))
            using (var output = File.Create(temporary))
            {
                var buffer = new byte[81920];
                int total = 0, count;
                while ((count = input.Read(buffer)) != 0)
                {
                    if ((total += count) > MaxImportBytes)
                        throw new IOException("The file is larger than 16 MB.");
                    output.Write(buffer, 0, count);
                }
                if (total == 0)
                    throw new IOException("The selected file is empty.");
            }
            File.Move(temporary, _file);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal Task<CredentialLoadResult> UnlockAsync(string password) => _vault.LoadCredentialsAsync(password);
    internal Task LockAsync() => _vault.LockAsync();

    internal EntrySummary[] List() => _vault.Credentials
        .Select(e => new EntrySummary(e.Id, e.Type,
            string.IsNullOrWhiteSpace(e.NameField.Value) ? "Untitled item" : e.NameField.Value,
            e.Login?.SiteField.Value ?? ""))
        .OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal Credential? Get(Guid id) => _vault.Credentials.FirstOrDefault(e => e.Id == id);

    internal Task RenameAsync(Guid id, string title)
    {
        var entry = Get(id)?.Clone() ?? throw new InvalidOperationException("The item is no longer available.");
        entry.NameField.Value = title;
        entry.LastModifiedTime = DateTime.UtcNow;
        return _vault.EditCredential(entry);
    }

#if DEBUG
    internal async Task<Guid> RunDemoAsync()
    {
        const string password = "Disposable simulator fixture only";
        if (await _vault.LoadCredentialsAsync(password, allowCreate: true) != CredentialLoadResult.Loaded)
            throw new InvalidOperationException("Failed to create the demo vault.");

        var id = Guid.Empty;
        foreach (var (title, domain, user) in new[]
        {
            ("GitHub", "github.example", "andrei@example.test"),
            ("Home Wi-Fi", "router.example", "guest"),
            ("Mail", "mail.example", "andrei@example.test"),
            ("Notion", "notes.example", "andrei@example.test"),
            ("Photo archive", "photos.example", "archive@example.test"),
            ("Travel", "travel.example", "andrei@example.test"),
        })
        {
            var entry = Credential.CreateNew();
            entry.NameField.Value = title == "GitHub" ? "GitHub draft" : title;
            entry.Login.SiteField.Value = domain;
            entry.Login.LoginField.Value = user;
            entry.Login.PasswordField.Value = "not-a-real-password";
            entry.CreationTime = entry.LastModifiedTime = DateTime.UtcNow;
            await _vault.AddCredential(entry);
            if (title == "GitHub") id = entry.Id;
        }

        await RenameAsync(id, "GitHub");
        await LockAsync();
        if (await UnlockAsync("Wrong simulator password") != CredentialLoadResult.Failed
            || await UnlockAsync(password) != CredentialLoadResult.Loaded
            || List().Length != 6 || Get(id)?.NameField.Value != "GitHub")
            throw new InvalidOperationException("The encrypted demo vault did not round-trip.");
        return id;
    }
#endif
}
