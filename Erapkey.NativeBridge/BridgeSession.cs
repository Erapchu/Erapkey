using Erapkey.Core.Localization;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Erapkey.Core.Sessions;
using Erapkey.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Erapkey.NativeBridge;

/// <summary>
/// One session of the bridge: the services of the app and the command table. <see cref="Call"/> runs a JSON command
/// to completion on the calling thread; calls may overlap (a lock may arrive while a sync runs).
/// </summary>
internal sealed partial class BridgeSession : IDisposable
{
    private delegate Task<object> Handler(JsonElement args);

    private readonly ServiceProvider _services;
    private readonly ILogger<BridgeSession> _logger;
    private readonly Dictionary<string, Handler> _handlers;
    private Action<string>? _eventSink;
    private int _disposed;

    public BridgeSession(BridgeConfig config)
    {
        // The app passes its preferred language ("ru-RU"); Core's own texts (month headers, "No date") follow it.
        LocalizationManager.Instance.Apply(config.Culture?.Split('-', '_')[0] ?? "system");
        _services = BridgeServices.Build(config);
        _logger = _services.GetRequiredService<ILogger<BridgeSession>>();
        Vaults = _services.GetRequiredService<VaultSession>();
        Settings = _services.GetRequiredService<AppSettingsService>();
        Vaults.StateChanged += () => Emit(new BridgeEvent("state", Unlocked: Vaults.IsUnlocked));
        _handlers = CreateHandlers();
    }

    public static BridgeSession Create(string configJson)
    {
        BridgeConfig? config;
        try
        {
            config = JsonSerializer.Deserialize(configJson, BridgeJson.Default.BridgeConfig);
        }
        catch (JsonException ex)
        {
            throw new BridgeException(ErrorCodes.InvalidRequest, "The session configuration is not valid JSON: " + ex.Message);
        }
        return new BridgeSession(config ?? throw new BridgeException(ErrorCodes.InvalidRequest, "The session configuration is missing."));
    }

    internal VaultSession Vaults { get; }
    internal AppSettingsService Settings { get; }

    /// <summary>Receives event JSON (state changes, sync stages). Called from any thread.</summary>
    public void SetEventSink(Action<string>? sink) => Volatile.Write(ref _eventSink, sink);

    /// <summary>Runs one command and returns the response envelope as JSON; never throws.</summary>
    public string Call(string requestJson) => CallAsync(requestJson).GetAwaiter().GetResult();

    public async Task<string> CallAsync(string requestJson)
    {
        string command = "?";
        try
        {
            var request = JsonSerializer.Deserialize(requestJson, BridgeJson.Default.BridgeRequest)
                ?? throw new BridgeException(ErrorCodes.InvalidRequest, "The request is empty.");
            command = request.Cmd ?? "";
            if (!_handlers.TryGetValue(command, out var handler))
                throw new BridgeException(ErrorCodes.UnknownCommand, $"Unknown command '{command}'.");

            var result = await handler(request.Args).ConfigureAwait(false);
            return Success(result);
        }
        catch (Exception ex)
        {
            var (code, message) = Map(ex);
            if (code == ErrorCodes.Internal)
                _logger.LogError(ex, "Command {Command} failed", command);
            return Failure(code, message);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        SetEventSink(null);
        // Disposing the container locks the vault (VaultSession is async-disposable only).
        _services.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private void Emit(BridgeEvent bridgeEvent)
    {
        var sink = Volatile.Read(ref _eventSink);
        if (sink is null)
            return;
        try
        {
            sink(JsonSerializer.Serialize(bridgeEvent, BridgeJson.Default.BridgeEvent));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The event handler failed");
        }
    }

    internal static (string Code, string Message) Map(Exception ex) => ex switch
    {
        BridgeException bridge => (bridge.Code, bridge.Message),
        VaultLockedException => (ErrorCodes.Locked, "The vault is locked."),
        EntryPatchException patch => (ErrorCodes.InvalidEntry, patch.Message),
        KeyNotFoundException missing => (ErrorCodes.NotFound, missing.Message),
        OperationCanceledException => (ErrorCodes.Cancelled, "The operation was cancelled."),
        HttpRequestException => (ErrorCodes.Network, "The network request failed."),
        JsonException json => (ErrorCodes.InvalidRequest, "The request is not valid: " + json.Message),
        UnsupportedVaultVersionException => (ErrorCodes.UnsupportedVaultVersion, "The vault was written by a newer Erapkey."),
        _ => (ErrorCodes.Internal, "Something went wrong in Erapkey Core."),
    };

    private static string Success(object result)
    {
        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("ok", true);
            writer.WritePropertyName("result");
            JsonSerializer.Serialize(writer, result, BridgeJson.Default.GetTypeInfo(result.GetType())
                ?? throw new InvalidOperationException($"{result.GetType().Name} is not in the bridge JSON context."));
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private static string Failure(string code, string message)
    {
        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("ok", false);
            writer.WriteStartObject("error");
            writer.WriteString("code", code);
            writer.WriteString("message", message);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private static T Args<T>(JsonElement args, JsonTypeInfo<T> typeInfo)
    {
        if (args.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            throw new BridgeException(ErrorCodes.InvalidRequest, "The command needs arguments.");
        return args.Deserialize(typeInfo) ?? throw new BridgeException(ErrorCodes.InvalidRequest, "The command needs arguments.");
    }

    private static T? OptionalArgs<T>(JsonElement args, JsonTypeInfo<T> typeInfo) where T : class =>
        args.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? null : args.Deserialize(typeInfo);

    private static object Opened(VaultOpenResult result) => result switch
    {
        VaultOpenResult.Opened => Empty.Instance,
        VaultOpenResult.WrongPassword => throw new BridgeException(ErrorCodes.WrongPassword, "The master password is wrong, or the file is not an Erapkey vault."),
        VaultOpenResult.NewerVersion => throw new BridgeException(ErrorCodes.UnsupportedVaultVersion, "The vault was written by a newer Erapkey."),
        VaultOpenResult.NoVault => throw new BridgeException(ErrorCodes.NoVault, "There is no vault on this device yet."),
        VaultOpenResult.VaultExists => throw new BridgeException(ErrorCodes.VaultExists, "A vault already exists on this device."),
        VaultOpenResult.PasswordTooShort => throw new BridgeException(ErrorCodes.PasswordTooShort,
            $"The master password needs at least {VaultSession.MinimumPasswordLength} characters."),
        VaultOpenResult.WrongKey => throw new BridgeException(ErrorCodes.WrongKey, "The saved key no longer opens the vault."),
        _ => throw new BridgeException(ErrorCodes.Internal, result.ToString()),
    };

    private static string CoreVersion { get; } =
        typeof(VaultSession).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(VaultSession).Assembly.GetName().Version?.ToString() ?? "0";

    private static bool FixtureAvailable =>
#if ERAPKEY_FIXTURE
        true;
#else
        false;
#endif

    private Dictionary<string, Handler> CreateHandlers()
    {
        var handlers = new Dictionary<string, Handler>(StringComparer.Ordinal)
        {
            ["app.info"] = _ => Task.FromResult<object>(new AppInfo(Contract.Version, CoreVersion, Vaults.VaultExists, Vaults.IsUnlocked, FixtureAvailable)),
            ["session.state"] = _ => Task.FromResult<object>(new SessionState(Vaults.VaultExists, Vaults.IsUnlocked)),
            ["vault.create"] = async args => Opened(await Vaults.CreateAsync(Args(args, BridgeJson.Default.PasswordArgs).Password).ConfigureAwait(false)),
            ["vault.import"] = async args =>
            {
                var import = Args(args, BridgeJson.Default.ImportArgs);
                return await AfterUnlockAsync(Opened(await Vaults.ImportAsync(import.Path, import.Password).ConfigureAwait(false))).ConfigureAwait(false);
            },
            ["session.unlock"] = async args => await AfterUnlockAsync(Opened(await Vaults.UnlockAsync(Args(args, BridgeJson.Default.PasswordArgs).Password).ConfigureAwait(false))).ConfigureAwait(false),
            ["session.lock"] = async _ =>
            {
                await Vaults.LockAsync().ConfigureAwait(false);
                return Empty.Instance;
            },
            ["entries.list"] = args => Task.FromResult<object>(ListEntries(OptionalArgs(args, BridgeJson.Default.ListArgs))),
            ["entries.get"] = args => Task.FromResult<object>(GetEntry(Args(args, BridgeJson.Default.IdArgs).Id)),
            ["entries.reveal"] = args => Task.FromResult<object>(Reveal(Args(args, BridgeJson.Default.RevealArgs))),
            ["entries.save"] = async args =>
            {
                var id = await Vaults.SaveEntryAsync(Args(args, BridgeJson.Default.EntryPatch)).ConfigureAwait(false);
                return new SavedEntry(GetEntry(id));
            },
            ["ssh.generate"] = args => Task.FromResult<object>(GenerateSshKey(OptionalArgs(args, BridgeJson.Default.CommentArgs)?.Comment)),
            ["card.check"] = args =>
            {
                var number = OptionalArgs(args, BridgeJson.Default.CardNumberArgs)?.Number;
                return Task.FromResult<object>(new CardCheck(CardNumbers.GetBrand(number), CardNumbers.IsValid(number)));
            },
            ["entries.trash"] = async args =>
            {
                await Vaults.TrashEntryAsync(Args(args, BridgeJson.Default.IdArgs).Id).ConfigureAwait(false);
                return Empty.Instance;
            },
            ["entries.move"] = async args =>
            {
                var move = Args(args, BridgeJson.Default.MoveArgs);
                await Vaults.MoveEntriesAsync(move.Ids ?? [], move.GroupId).ConfigureAwait(false);
                return Empty.Instance;
            },
            ["trash.list"] = async _ => await ListTrashAsync().ConfigureAwait(false),
            ["entries.restore"] = async args =>
            {
                await Vaults.RestoreEntriesAsync(Args(args, BridgeJson.Default.IdsArgs).Ids ?? []).ConfigureAwait(false);
                return Empty.Instance;
            },
            ["entries.purge"] = async args =>
            {
                await Vaults.PurgeEntriesAsync(Args(args, BridgeJson.Default.IdsArgs).Ids ?? []).ConfigureAwait(false);
                return Empty.Instance;
            },
            ["groups.save"] = async args =>
            {
                var group = Args(args, BridgeJson.Default.GroupArgs);
                var saved = await Vaults.SaveGroupAsync(group.Id, group.Name ?? "", group.Icon).ConfigureAwait(false);
                return new GroupInfo(saved.Id, saved.Name, saved.Icon);
            },
            ["groups.delete"] = async args =>
            {
                await Vaults.DeleteGroupAsync(Args(args, BridgeJson.Default.IdArgs).Id).ConfigureAwait(false);
                return Empty.Instance;
            },
            ["totp.code"] = args => Task.FromResult<object>(TotpCodeOf(Args(args, BridgeJson.Default.IdArgs).Id)),
            ["totp.parseLink"] = args => Task.FromResult<object>(ParseTotp(OptionalArgs(args, BridgeJson.Default.TextArgs)?.Text)),
            ["settings.get"] = _ => Task.FromResult<object>(CurrentSettings()),
            ["settings.set"] = async args => await SetSettingsAsync(Args(args, BridgeJson.Default.SettingsPatch)).ConfigureAwait(false),
        };
#if ERAPKEY_FIXTURE
        handlers["debug.seedFixture"] = async args => await SeedFixtureAsync(Args(args, BridgeJson.Default.FixtureArgs).Password).ConfigureAwait(false);
#endif
        return handlers;
    }

    // ---- Entries ----

    private EntryList ListEntries(ListArgs? args)
    {
        var vault = Vaults.Vault;
        var sort = Settings.Sort;
        var order = Settings.Order;
        var assignments = vault.GroupAssignments;
        IEnumerable<Credential> entries = vault.Credentials;
        var total = vault.Credentials.Count;

        if (args?.GroupId is { } groupId)
            entries = entries.Where(c => assignments.TryGetValue(c.Id, out var g) && g == groupId);
        if (!string.IsNullOrWhiteSpace(args?.Query))
        {
            var search = new CredentialSearch(args.Query.Trim());
            entries = entries.Where(c => search.MatchesAny(EntryTexts.SearchTexts(c)));
        }

        var culture = LocalizationManager.Instance.Culture;
        var noDate = LocalizationManager.Instance["NoDate"];
        var sorted = EntryOrdering.Sort(entries, sort, order, EntryTexts.Title,
            c => c.CreationTime.ToLocalTime(), c => c.LastModifiedTime.ToLocalTime());
        var rows = sorted.Select(c => new EntryRow(
            c.Id, c.Type, EntryTexts.Title(c), EntryTexts.Subtitle(c),
            c.Type == CredentialType.Login && !string.IsNullOrWhiteSpace(c.Login?.SiteField?.Value) ? c.Login.SiteField.Value : null,
            assignments.TryGetValue(c.Id, out var group) ? group : null,
            EntryOrdering.GetGroupKey(sort, EntryTexts.Title(c), c.CreationTime.ToLocalTime(), c.LastModifiedTime.ToLocalTime()) switch
            {
                DateTime month => month.ToString("Y", culture),
                string initial => initial,
                _ => noDate,
            },
            Contract.Time(c.CreationTime), Contract.Time(c.LastModifiedTime),
            c.Type == CredentialType.Login && c.Login?.Totp is not null)).ToArray();

        var groups = vault.PasswordGroups.Select(g => new GroupInfo(g.Id, g.Name, g.Icon)).ToArray();
        return new EntryList(sort, order, total, rows, groups);
    }

    private Credential FindEntry(Guid id) =>
        Vaults.Vault.Credentials.FirstOrDefault(c => c.Id == id)
        ?? throw new BridgeException(ErrorCodes.NotFound, "The entry does not exist or is in the trash.");

    private EntryDetail GetEntry(Guid id)
    {
        var vault = Vaults.Vault;
        var entry = FindEntry(id);
        LoginDetail? login = null;
        CardDetail? card = null;
        HostDetail? host = null;
        SshKeyDetail? sshKey = null;

        switch (entry.Type)
        {
            case CredentialType.Card when entry.Card is { } data:
                var brand = data.Brand ?? CardNumbers.GetBrand(data.Number);
                card = new CardDetail(data.Holder, CardNumbers.MaskAllButLast4(data.Number), data.Expiry,
                    Expired: !string.IsNullOrWhiteSpace(data.Expiry) && CardNumbers.IsExpired(data.Expiry, DateTime.Today),
                    ExpiryInvalid: !string.IsNullOrWhiteSpace(data.Expiry) && !CardNumbers.TryParseExpiry(data.Expiry, out _, out _),
                    NumberLooksWrong: !string.IsNullOrWhiteSpace(data.Number) && !CardNumbers.IsValid(data.Number),
                    brand, !string.IsNullOrWhiteSpace(data.Number), !string.IsNullOrEmpty(data.Cvv), !string.IsNullOrEmpty(data.Pin),
                    BrandChosen: data.Brand is not null);
                break;
            case CredentialType.Host when entry.Host is { } data:
                var key = data.SshKeyId is { } keyId ? vault.Credentials.FirstOrDefault(c => c.Id == keyId) : null;
                host = HostInfo(data, key);
                break;
            case CredentialType.SshKey when entry.SshKey is { } data:
                SshKeys.TryParsePublicKey(data.PublicKey, out var keyType, out var fingerprint, out _);
                sshKey = new SshKeyDetail(data.PublicKey, keyType, fingerprint,
                    !string.IsNullOrWhiteSpace(data.PrivateKey), !string.IsNullOrEmpty(data.Passphrase));
                break;
            case CredentialType.Login when entry.Login is { } data:
                login = new LoginDetail(data.LoginField?.Value, data.SiteField?.Value,
                    !string.IsNullOrEmpty(data.PasswordField?.Value), data.Totp is not null,
                    data.PasswordHistory
                        .Select((h, index) => new PasswordHistoryInfo(index, Contract.Time(h.ChangedAtUtc)))
                        .OrderByDescending(h => h.ChangedAt)
                        .ToArray());
                break;
        }

        var assignments = vault.GroupAssignments;
        return new EntryDetail(entry.Id, entry.Type, EntryTexts.Title(entry), entry.OtherField?.Value,
            assignments.TryGetValue(entry.Id, out var group) ? group : null, Contract.Time(entry.CreationTime), Contract.Time(entry.LastModifiedTime),
            entry.AdditionalFields.Select(f => new FieldInfo(f.Name ?? "", f.Value ?? "")).ToArray(),
            login, card, host, sshKey);
    }

    private static HostDetail HostInfo(HostData data, Credential? key) =>
        new(data.Hostname, data.Port ?? HostData.DefaultPort, data.Username, data.SshKeyId, key is null ? null : EntryTexts.Title(key));

    /// <summary>One secret field of one entry, for copying or showing it.</summary>
    private RevealResult Reveal(RevealArgs args)
    {
        var entry = FindEntry(args.Id);
        string? value = args.Field switch
        {
            "password" => entry.Login?.PasswordField?.Value,
            "history" => args.Index is { } index && entry.Login?.PasswordHistory is { } history && index >= 0 && index < history.Count
                ? history[index].Password
                : throw new BridgeException(ErrorCodes.NotFound, "There is no such password in the history."),
            "cardNumber" => entry.Card?.Number,
            "cvv" => entry.Card?.Cvv,
            "pin" => entry.Card?.Pin,
            "privateKey" => entry.SshKey?.PrivateKey,
            "passphrase" => entry.SshKey?.Passphrase,
            _ => throw new BridgeException(ErrorCodes.InvalidRequest, $"Unknown secret field '{args.Field}'."),
        };
        return new RevealResult(value ?? "");
    }

    private TotpCode TotpCodeOf(Guid id)
    {
        var configuration = FindEntry(id).Login?.Totp
            ?? throw new BridgeException(ErrorCodes.NotFound, "The entry has no one-time code.");
        if (!TotpService.TryGetCode(configuration, DateTime.UtcNow, out var code, out var seconds))
            throw new BridgeException(ErrorCodes.InvalidRequest, "The one-time code settings of the entry are not valid.");
        return new TotpCode(code, seconds, configuration.PeriodSeconds);
    }

    /// <summary>What a scanned or pasted one-time code key holds, without the secret; the app sends the text on save.</summary>
    private static TotpPreview ParseTotp(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !TotpService.TryParse(text, out var configuration))
            throw new BridgeException(ErrorCodes.InvalidEntry, "This is not a one-time code key: expected an otpauth://totp/ link or a Base32 secret.");
        TotpService.TryGetCode(configuration, DateTime.UtcNow, out var code, out var seconds);
        var (issuer, account) = TotpService.ReadLabel(text);
        return new TotpPreview(issuer, account, configuration.Digits, configuration.PeriodSeconds, configuration.Algorithm, code, seconds);
    }

    // ---- Trash ----

    private async Task<TrashList> ListTrashAsync()
    {
        var items = await Vaults.ListTrashAsync().ConfigureAwait(false);
        var vault = Vaults.Vault;
        var groups = vault.PasswordGroups.ToDictionary(g => g.Id);
        var rows = items.Select(item =>
        {
            var groupId = vault.GetGroupId(item.Credential.Id);
            return new TrashRow(item.Credential.Id, item.Credential.Type, EntryTexts.Title(item.Credential), EntryTexts.Subtitle(item.Credential),
                groupId, groupId is { } id && groups.TryGetValue(id, out var group) ? group.Name : null,
                Contract.Time(item.DeletedAt), Contract.Time(item.PurgeAt));
        }).ToArray();
        return new TrashList((int)VaultSession.TrashRetention.TotalDays, rows);
    }

    /// <summary>The steps after a successful unlock: entries whose time in the trash is over are deleted, as on Windows.</summary>
    private async Task<object> AfterUnlockAsync(object opened)
    {
        try
        {
            await Vaults.PurgeExpiredTrashAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to purge expired entries from the trash");
        }
        return opened;
    }

    private static GeneratedSshKey GenerateSshKey(string? comment)
    {
        var (privateKey, publicKey) = SshKeys.GenerateEd25519(comment ?? "");
        SshKeys.TryParsePublicKey(publicKey, out var keyType, out var fingerprint, out _);
        return new GeneratedSshKey(privateKey, publicKey, keyType, fingerprint);
    }

    // ---- Settings ----

    private SettingsInfo CurrentSettings() =>
        new(Settings.Sort, Settings.Order, Settings.Settings.IdleLockTimeout, Settings.ThemeMode);

    private async Task<object> SetSettingsAsync(SettingsPatch patch)
    {
        if (patch.Sort is { } sort)
            Settings.Sort = sort;
        if (patch.Order is { } order)
            Settings.Order = order;
        if (patch.IdleLockTimeout is { } timeout)
            Settings.Settings.IdleLockTimeout = timeout;
        if (patch.Theme is { } theme)
            Settings.ThemeMode = theme;
        await Settings.Save().ConfigureAwait(false);
        return CurrentSettings();
    }
}
