using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Erapkey.Core.Models;
using Erapkey.Core.Services;

namespace Erapkey.NativeBridge;

public static class VaultExports
{
    // Returned UTF-8 allocations belong to this framework. Swift must call erapkey_free.
    [UnmanagedCallersOnly(EntryPoint = "erapkey_read_vault")]
    public static nint ReadVault(nint filePath, nint masterPassword)
    {
        try
        {
            if (Marshal.PtrToStringUTF8(filePath) is not { Length: > 0 } path
                || Marshal.PtrToStringUTF8(masterPassword) is not { Length: > 0 } password)
                return 0;
            using var stream = File.OpenRead(path);
            if (stream.Length is <= 0 or > 16 * 1024 * 1024)
                return 0;
            return Serialize(Read(stream, password));
        }
        catch (Exception) { return 0; }
    }

    [UnmanagedCallersOnly(EntryPoint = "erapkey_free")]
    public static void Free(nint pointer) => Marshal.FreeCoTaskMem(pointer);

#if IOS_PREVIEW_DEMO
    // Demo capture is not a second data model: it creates a real encrypted Core vault and reads it back.
    // CI enables this export only in the simulator framework.
    [UnmanagedCallersOnly(EntryPoint = "erapkey_read_demo")]
    public static nint ReadDemo()
    {
        try
        {
            const string password = "Simulator fixture; not a real credential";
            var sample = new PasswordVault();
            foreach (var (name, site, account) in new[]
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
                entry.NameField.Value = name;
                entry.Login.SiteField.Value = site;
                entry.Login.LoginField.Value = account;
                entry.Login.PasswordField.Value = "this-is-example-data";
                entry.CreationTime = entry.LastModifiedTime = DateTime.UtcNow;
                sample.Credentials.Add(entry);
            }

            using var encrypted = new MemoryStream();
            new CryptoService().EncryptToStream(sample, encrypted, password);
            encrypted.Position = 0;
            var rows = Read(encrypted, password);
            return rows.Length == sample.Credentials.Count ? Serialize(rows) : 0;
        }
        catch (Exception) { return 0; }
    }
#endif

    private static EntryPreview[] Read(Stream encrypted, string password)
    {
        var vault = CredentialsCryptoService.ReadVault(new CryptoService(), encrypted, password, out var key);
        using var releaseKey = key;
        return vault.Credentials
            .Where(item => !vault.Trash.TryGetValue(item.Id, out var state) || !state.IsTrashed)
            .Select(item => new EntryPreview(item.Id, item.NameField.Value ?? "Untitled item",
                item.Type.ToString(), item.Login?.SiteField.Value, item.Login?.LoginField.Value))
            .OrderBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static nint Serialize(EntryPreview[] rows) =>
        Marshal.StringToCoTaskMemUTF8(JsonSerializer.Serialize(rows, BridgeJson.Default.EntryPreviewArray));
}

internal sealed record EntryPreview(Guid Id, string Title, string Kind, string? Website, string? Username);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(EntryPreview[]))]
internal sealed partial class BridgeJson : JsonSerializerContext { }
