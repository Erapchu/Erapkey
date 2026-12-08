using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Erapkey.WinUI.Helpers;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Erapkey.WinUI.ViewModels;

/// <summary>Asks the window to put text on the clipboard and say so.</summary>
public sealed record CopyRequest(string Text);

/// <summary>Asks the window to show a short status message.</summary>
public sealed record StatusRequest(string Text);

/// <summary>The fields of one entry type. The details card picks its view and editor by the subclass.</summary>
public abstract partial class EntryData : ObservableObject
{
    public abstract CredentialType Type { get; }

    /// <summary>Icon of the entry in the list and the card header.</summary>
    public abstract string Glyph { get; }

    /// <summary>Second line of the entry in the list.</summary>
    public abstract string Subtitle { get; }

    public abstract EntryData Clone();

    /// <summary>Hides every revealed secret, as the WPF views do for every entry shown.</summary>
    public virtual void HideSecrets() { }

    [RelayCommand]
    private void Copy(string? text)
    {
        if (!string.IsNullOrEmpty(text))
            WeakReferenceMessenger.Default.Send(new CopyRequest(text));
    }

    protected static string Typed(CredentialType type) => type switch
    {
        CredentialType.Login => "\uE8D7",
        CredentialType.SshKey => "\uE756",
        CredentialType.Card => "\uE8C7",
        CredentialType.Host => "\uE977",
        _ => "\uE8A5"
    };
}

public sealed partial class PasswordHistoryItem(DateTime changedAt, string password) : ObservableObject
{
    public DateTime ChangedAt { get; } = changedAt;
    public string Password { get; } = password;
    public string ChangedAtText => Ui.Date(ChangedAt);

    [ObservableProperty]
    public partial bool IsRevealed { get; set; }

    [RelayCommand]
    private void Copy() => WeakReferenceMessenger.Default.Send(new CopyRequest(Password));
}

public sealed partial class LoginEntry : EntryData
{
    public override CredentialType Type => CredentialType.Login;

    /// <summary>No favicons in the mock-up: every login shows the default site icon.</summary>
    public override string Glyph => "\uE774";

    public override string Subtitle => Login;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle))]
    public partial string Login { get; set; } = "";

    [ObservableProperty]
    public partial string Password { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWebsite), nameof(WebsitePrefix), nameof(WebsiteHost), nameof(WebsiteSuffix), nameof(WebsiteUri))]
    public partial string Website { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTotp), nameof(ShowCurrentTotp), nameof(ShowTotpSetup))]
    public partial TotpConfiguration? Totp { get; set; }

    [ObservableProperty]
    public partial bool IsPasswordRevealed { get; set; }

    [ObservableProperty]
    public partial string TotpCode { get; set; } = "";

    [ObservableProperty]
    public partial double TotpSeconds { get; set; }

    /// <summary>Editor only: the current code is to be removed when the draft is saved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCurrentTotp), nameof(ShowTotpSetup))]
    public partial bool RemoveTotp { get; set; }

    /// <summary>Editor only: a new secret or otpauth:// link.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInvalidTotp))]
    public partial string TotpSetup { get; set; } = "";

    public ObservableCollection<PasswordHistoryItem> History { get; init; } = [];

    public bool HasTotp => Totp is not null;
    public bool ShowCurrentTotp => Totp is not null && !RemoveTotp;
    public bool ShowTotpSetup => !ShowCurrentTotp;
    public bool HasInvalidTotp => !string.IsNullOrWhiteSpace(TotpSetup) && !TotpService.TryParse(TotpSetup, out _);
    public double TotpPeriod => Totp?.PeriodSeconds ?? 30;
    public bool HasHistory => History.Count > 0;
    public string HistoryTitle => $"{L.Get("PasswordHistory")} ({History.Count})";

    public bool HasWebsite => !string.IsNullOrWhiteSpace(Website);
    public Uri? WebsiteUri => Uri.TryCreate(Website, UriKind.Absolute, out var uri) ? uri : null;
    public string WebsitePrefix => SplitWebsite().Prefix;
    public string WebsiteHost => SplitWebsite().Host;
    public string WebsiteSuffix => SplitWebsite().Suffix;

    private PasswordStrength _strength = PasswordStrength.Empty;
    private PasswordStrength Strength => _strength;
    public bool HasStrength => Strength != PasswordStrength.Empty;
    public string StrengthText => HasStrength ? L.Get($"PasswordStrength{Strength}") : "";
    public double StrengthValue => Strength == PasswordStrength.NotRated ? 0 : (int)Strength;
    public bool StrengthIsWeak => Strength is PasswordStrength.VeryWeak or PasswordStrength.Weak;
    public bool StrengthIsFair => Strength == PasswordStrength.Fair;

    partial void OnPasswordChanged(string value)
    {
        _strength = PasswordStrengthEstimator.Evaluate(value ?? "");
        OnPropertyChanged(nameof(HasStrength));
        OnPropertyChanged(nameof(StrengthText));
        OnPropertyChanged(nameof(StrengthValue));
        OnPropertyChanged(nameof(StrengthIsWeak));
        OnPropertyChanged(nameof(StrengthIsFair));
    }

    public void UpdateTotp(DateTime utcNow)
    {
        if (Totp is { } totp && TotpService.TryGetCode(totp, utcNow, out var code, out var seconds))
        {
            TotpCode = code.Length == 6 ? $"{code[..3]} {code[3..]}" : code;
            TotpSeconds = seconds;
        }
        else
        {
            TotpCode = "";
            TotpSeconds = 0;
        }
    }

    [RelayCommand]
    private void CopyTotp()
    {
        if (!string.IsNullOrEmpty(TotpCode))
            CopyCommand.Execute(TotpCode.Replace(" ", ""));
    }

    [RelayCommand]
    private void RemoveCurrentTotp() => RemoveTotp = true;

    [RelayCommand]
    private void PasteTotpQr() =>
        WeakReferenceMessenger.Default.Send(new StatusRequest("Reading a QR code is not part of the mock-up."));

    public override void HideSecrets()
    {
        IsPasswordRevealed = false;
        foreach (var item in History)
            item.IsRevealed = false;
    }

    public override EntryData Clone() => new LoginEntry
    {
        Login = Login,
        Password = Password,
        Website = Website,
        Totp = Totp,
        History = new(History.Select(h => new PasswordHistoryItem(h.ChangedAt, h.Password)))
    };

    private (string Prefix, string Host, string Suffix) SplitWebsite()
    {
        var text = Website?.Trim() ?? "";
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
            return ("", text, "");
        var start = text.IndexOf(uri.Host, StringComparison.OrdinalIgnoreCase);
        return start < 0
            ? ("", text, "")
            : (text[..start], text.Substring(start, uri.Host.Length), text[(start + uri.Host.Length)..]);
    }
}

public sealed partial class CardEntry : EntryData
{
    public override CredentialType Type => CredentialType.Card;
    public override string Glyph => Typed(Type);
    public override string Subtitle => Digits.Length >= 4 ? "•••• " + Digits[^4..] : Holder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle), nameof(FormattedNumber), nameof(MaskedNumber), nameof(HasNumber), nameof(BrandName), nameof(BrandShort))]
    public partial string Number { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle), nameof(HasHolder))]
    public partial string Holder { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExpiry), nameof(IsExpired))]
    public partial string Expiry { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCvv))]
    public partial string Cvv { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPin))]
    public partial string Pin { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BrandName), nameof(BrandShort))]
    public partial CardBrand? Brand { get; set; }

    [ObservableProperty]
    public partial bool IsNumberRevealed { get; set; }

    [ObservableProperty]
    public partial bool IsCvvRevealed { get; set; }

    [ObservableProperty]
    public partial bool IsPinRevealed { get; set; }

    public string Digits => new((Number ?? "").Where(char.IsDigit).ToArray());
    public bool HasNumber => Digits.Length > 0;
    public bool HasHolder => !string.IsNullOrWhiteSpace(Holder);
    public bool HasExpiry => !string.IsNullOrWhiteSpace(Expiry);
    public bool HasCvv => !string.IsNullOrEmpty(Cvv);
    public bool HasPin => !string.IsNullOrEmpty(Pin);

    public string FormattedNumber => string.Join(' ', Digits.Chunk(4).Select(c => new string(c)));
    public string MaskedNumber => string.Join(' ', Digits.Chunk(4).Select((c, i) =>
        (i + 1) * 4 >= Digits.Length ? new string(c) : new string('●', c.Length)));

    public bool IsExpired => DateTime.TryParseExact(Expiry, "MM/yy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        && date.AddMonths(1) <= DateTime.Today;

    public string BrandName => Brand switch
    {
        CardBrand.Visa => "Visa",
        CardBrand.Mastercard => "Mastercard",
        CardBrand.Mir => "Mir",
        CardBrand.AmericanExpress => "American Express",
        CardBrand.UnionPay => "UnionPay",
        CardBrand.Jcb => "JCB",
        CardBrand.Maestro => "Maestro",
        CardBrand.Discover => "Discover",
        _ => ""
    };

    /// <summary>Short brand mark on the card badge; the WPF client draws real logos.</summary>
    public string BrandShort => Brand switch
    {
        CardBrand.Visa => "VISA",
        CardBrand.Mastercard => "MC",
        CardBrand.Mir => "МИР",
        CardBrand.AmericanExpress => "AMEX",
        CardBrand.UnionPay => "UP",
        CardBrand.Jcb => "JCB",
        CardBrand.Maestro => "MAE",
        CardBrand.Discover => "DISC",
        _ => "CARD"
    };

    public override void HideSecrets() => IsNumberRevealed = IsCvvRevealed = IsPinRevealed = false;

    public override EntryData Clone() => new CardEntry
    {
        Number = Number, Holder = Holder, Expiry = Expiry, Cvv = Cvv, Pin = Pin, Brand = Brand
    };
}

public sealed partial class HostEntry : EntryData
{
    public override CredentialType Type => CredentialType.Host;
    public override string Glyph => Typed(Type);
    public override string Subtitle => HasUsername ? $"{Username}@{Hostname}" : Hostname;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle), nameof(HasHostname), nameof(SshCommand))]
    public partial string Hostname { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SshCommand))]
    public partial double Port { get; set; } = HostData.DefaultPort;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle), nameof(HasUsername), nameof(SshCommand))]
    public partial string Username { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSshKey))]
    public partial SshKeyOption? SshKey { get; set; }

    public bool HasHostname => !string.IsNullOrWhiteSpace(Hostname);
    public bool HasUsername => !string.IsNullOrWhiteSpace(Username);
    public bool HasSshKey => SshKey is { Id: not null };
    public string PortText => ((int)Port).ToString(CultureInfo.InvariantCulture);

    public string SshCommand => (int)Port == HostData.DefaultPort
        ? $"ssh {Subtitle}"
        : $"ssh -p {(int)Port} {Subtitle}";

    /// <summary>The SSH keys a host can use; filled by the passwords page.</summary>
    public IReadOnlyList<SshKeyOption> SshKeyOptions { get; set; } = new List<SshKeyOption>();

    [RelayCommand]
    private void CopySshCommand() => CopyCommand.Execute(SshCommand);

    [RelayCommand]
    private void ConnectSsh() =>
        WeakReferenceMessenger.Default.Send(new StatusRequest($"{L.Get("ConnectSsh")}: {SshCommand}"));

    public override EntryData Clone() => new HostEntry
    {
        Hostname = Hostname, Port = Port, Username = Username, SshKey = SshKey, SshKeyOptions = SshKeyOptions
    };
}

public sealed record SshKeyOption(Guid? Id, string Name, string? KeyType)
{
    public static SshKeyOption None { get; } = new(null, L.Get("NoSshKey"), null);
    public bool HasKeyType => !string.IsNullOrEmpty(KeyType);
    public override string ToString() => Name;
}

public sealed partial class SshKeyEntry : EntryData
{
    public override CredentialType Type => CredentialType.SshKey;
    public override string Glyph => Typed(Type);
    public override string Subtitle => KeyType;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPublicKey))]
    public partial string PublicKey { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPrivateKey))]
    public partial string PrivateKey { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPassphrase))]
    public partial string Passphrase { get; set; } = "";

    public string KeyType { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public bool IsEncrypted { get; set; }

    [ObservableProperty]
    public partial bool IsPrivateKeyRevealed { get; set; }

    [ObservableProperty]
    public partial bool IsPassphraseRevealed { get; set; }

    public bool HasPublicKey => !string.IsNullOrWhiteSpace(PublicKey);
    public bool HasPrivateKey => !string.IsNullOrWhiteSpace(PrivateKey);
    public bool HasPassphrase => !string.IsNullOrEmpty(Passphrase);
    public bool HasKeyInfo => !string.IsNullOrEmpty(Fingerprint);
    public string FingerprintText => $"{Fingerprint} ({KeyType})";

    [RelayCommand]
    private void SavePrivateKey() =>
        WeakReferenceMessenger.Default.Send(new StatusRequest("Saving a key to a file is not part of the mock-up."));

    [RelayCommand]
    private void ImportKey() =>
        WeakReferenceMessenger.Default.Send(new StatusRequest("Importing a key file is not part of the mock-up."));

    public override void HideSecrets() => IsPrivateKeyRevealed = IsPassphraseRevealed = false;

    public override EntryData Clone() => new SshKeyEntry
    {
        PublicKey = PublicKey, PrivateKey = PrivateKey, Passphrase = Passphrase,
        KeyType = KeyType, Fingerprint = Fingerprint, IsEncrypted = IsEncrypted
    };
}
