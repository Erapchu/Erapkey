using Erapkey.Core.Models;
using Erapkey.Core.Settings;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Erapkey.NativeBridge;

// The JSON contract between Erapkey.Core and the Swift app. Swift mirrors these records as Codable structs in
// Erapkey.SwiftUI/Sources/Core/Contract.swift; change both together and bump ContractVersion when a change is not additive.
// Field names are camelCase; enums are strings; times are Unix milliseconds (UTC). See docs/ios.md.

internal static class Contract
{
    public static long Time(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    public static long Time(DateTimeOffset time) => time.ToUnixTimeMilliseconds();

    /// <summary>Checked by the app at startup: it refuses to open a vault through a bridge of another version.</summary>
    public const int Version = 1;
}

/// <summary>Error codes the app can act on; anything else is <see cref="Internal"/>.</summary>
internal static class ErrorCodes
{
    public const string Locked = "locked";
    public const string WrongPassword = "wrong_password";
    public const string UnsupportedVaultVersion = "unsupported_vault_version";
    public const string NoVault = "no_vault";
    public const string VaultExists = "vault_exists";
    public const string PasswordTooShort = "password_too_short";
    public const string WrongKey = "wrong_key";
    public const string NotFound = "not_found";
    public const string Conflict = "conflict";
    public const string Network = "network";
    public const string Cancelled = "cancelled";
    public const string NeedsCloudPassword = "needs_cloud_password";
    public const string InvalidRequest = "invalid_request";
    /// <summary>An entry cannot be saved as it is; the message is for the user.</summary>
    public const string InvalidEntry = "invalid_entry";
    public const string UnknownCommand = "unknown_command";
    public const string Internal = "internal";
}

/// <summary>A failure the bridge reports with a stable code.</summary>
internal sealed class BridgeException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

// ---- Session configuration (erapkey_session_create) ----

// DeviceKey: base64 of the 32-byte device key from the Keychain; protects cloud tokens.
internal sealed record BridgeConfig(
    string DataDirectory,
    string? DeviceKey,
    string? Culture,
    OAuthClientConfig? Yandex,
    OAuthClientConfig? Google);

internal sealed record OAuthClientConfig(string? ClientId, string? RedirectUri, string? DeviceId, string? DeviceName);

// ---- Requests ----

internal sealed record BridgeRequest(string Cmd, JsonElement Args);

internal sealed record PasswordArgs(string Password);
internal sealed record ImportArgs(string Path, string Password);
internal sealed record ListArgs(string? Query, Guid? GroupId);
internal sealed record FixtureArgs(string Password);
internal sealed record IdArgs(Guid Id);
internal sealed record RevealArgs(Guid Id, string Field, int? Index);
internal sealed record CommentArgs(string? Comment);
internal sealed record CardNumberArgs(string? Number);
internal sealed record TextArgs(string? Text);
internal sealed record IdsArgs(Guid[]? Ids);
// GroupId null or all zeros takes the entries out of their groups.
internal sealed record MoveArgs(Guid[]? Ids, Guid? GroupId);
// Id null creates a group; Icon null keeps the stored icon (a Segoe Fluent glyph, as the Windows app stores it).
internal sealed record GroupArgs(Guid? Id, string? Name, string? Icon);
// entries.save takes Erapkey.Core.Sessions.EntryPatch as it is.
internal sealed record SettingsPatch(SortType? Sort, OrderType? Order, IdleLockTimeout? IdleLockTimeout, AppTheme? Theme);

// ---- Results ----

internal sealed record Empty
{
    public static Empty Instance { get; } = new();
}

internal sealed record AppInfo(int ContractVersion, string CoreVersion, bool VaultExists, bool Unlocked, bool FixtureAvailable);
internal sealed record SessionState(bool VaultExists, bool Unlocked);

internal sealed record EntryList(SortType Sort, OrderType Order, int Total, EntryRow[] Items, GroupInfo[] Groups);

/// <summary>A list row: display fields only, never a secret.</summary>
internal sealed record EntryRow(
    Guid Id, CredentialType Kind, string Title, string Subtitle, string? Website, Guid? GroupId,
    string Header, long CreatedAt, long ModifiedAt, bool HasTotp);

internal sealed record GroupInfo(Guid Id, string Name, string? Icon);

/// <summary>One entry with its non-secret fields; secrets come one at a time from <c>entries.reveal</c>.</summary>
internal sealed record EntryDetail(
    Guid Id, CredentialType Kind, string Title, string? Notes, Guid? GroupId, long CreatedAt, long ModifiedAt,
    FieldInfo[] ExtraFields, LoginDetail? Login, CardDetail? Card, HostDetail? Host, SshKeyDetail? SshKey);

internal sealed record FieldInfo(string Name, string Value);
internal sealed record LoginDetail(string? Username, string? Website, bool HasPassword, bool HasTotp, PasswordHistoryInfo[] History);
internal sealed record PasswordHistoryInfo(int Index, long ChangedAt);
internal sealed record CardDetail(
    string? Holder, string? MaskedNumber, string? Expiry, bool Expired, bool ExpiryInvalid, bool NumberLooksWrong,
    CardBrand Brand, bool HasNumber, bool HasCvv, bool HasPin, bool BrandChosen = false);
internal sealed record HostDetail(string? Hostname, int Port, string? Username, Guid? SshKeyId, string? SshKeyTitle);
internal sealed record SshKeyDetail(string? PublicKey, string? KeyType, string? Fingerprint, bool HasPrivateKey, bool HasPassphrase);

internal sealed record RevealResult(string Value);
internal sealed record TotpCode(string Code, int SecondsLeft, int Period);

internal sealed record SavedEntry(EntryDetail Entry);
internal sealed record GeneratedSshKey(string PrivateKey, string PublicKey, string? KeyType, string? Fingerprint);
internal sealed record CardCheck(CardBrand Brand, bool Valid);
internal sealed record TotpPreview(string? Issuer, string? Account, int Digits, int Period, TotpAlgorithm Algorithm, string? Code, int SecondsLeft);

internal sealed record TrashList(int RetentionDays, TrashRow[] Items);
/// <summary>An entry in the trash; GroupId and GroupName are the group it returns to, when that group still exists.</summary>
internal sealed record TrashRow(
    Guid Id, CredentialType Kind, string Title, string Subtitle, Guid? GroupId, string? GroupName, long DeletedAt, long PurgeAt);

internal sealed record SettingsInfo(SortType Sort, OrderType Order, IdleLockTimeout IdleLockTimeout, AppTheme Theme);

// ---- Events ----

internal sealed record BridgeEvent(string Event, bool? Unlocked = null, string? Cloud = null, string? Stage = null);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(BridgeConfig))]
[JsonSerializable(typeof(BridgeRequest))]
[JsonSerializable(typeof(PasswordArgs))]
[JsonSerializable(typeof(ImportArgs))]
[JsonSerializable(typeof(ListArgs))]
[JsonSerializable(typeof(FixtureArgs))]
[JsonSerializable(typeof(IdArgs))]
[JsonSerializable(typeof(RevealArgs))]
[JsonSerializable(typeof(SettingsPatch))]
[JsonSerializable(typeof(CommentArgs))]
[JsonSerializable(typeof(CardNumberArgs))]
[JsonSerializable(typeof(Erapkey.Core.Sessions.EntryPatch))]
[JsonSerializable(typeof(SavedEntry))]
[JsonSerializable(typeof(GeneratedSshKey))]
[JsonSerializable(typeof(CardCheck))]
[JsonSerializable(typeof(TextArgs))]
[JsonSerializable(typeof(IdsArgs))]
[JsonSerializable(typeof(MoveArgs))]
[JsonSerializable(typeof(GroupArgs))]
[JsonSerializable(typeof(GroupInfo))]
[JsonSerializable(typeof(TotpPreview))]
[JsonSerializable(typeof(TrashList))]
[JsonSerializable(typeof(Empty))]
[JsonSerializable(typeof(AppInfo))]
[JsonSerializable(typeof(SessionState))]
[JsonSerializable(typeof(EntryList))]
[JsonSerializable(typeof(EntryDetail))]
[JsonSerializable(typeof(RevealResult))]
[JsonSerializable(typeof(TotpCode))]
[JsonSerializable(typeof(SettingsInfo))]
[JsonSerializable(typeof(BridgeEvent))]
internal sealed partial class BridgeJson : JsonSerializerContext { }
