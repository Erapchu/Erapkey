using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Erapkey.Core.Localization;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.Services;
using Microsoft.UI.Xaml.Media;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Erapkey.WinUI.ViewModels;

/// <summary>Asks the window to put text on the clipboard and say so.</summary>
public sealed record CopyRequest(string Text);

/// <summary>Asks the window to show a short status message.</summary>
public sealed record StatusRequest(string Text);

/// <summary>
/// The fields of one entry type, over the model block of that type. The details card picks its view and editor by the
/// subclass; the list and the search use only the members of this class.
/// </summary>
public abstract partial class EntryData(EntryViewModel entry) : ObservableObject
{
    /// <summary>The entry this belongs to.</summary>
    public EntryViewModel Entry { get; } = entry;

    public abstract CredentialType Type { get; }

    /// <summary>Icon of the entry in the list and the card header.</summary>
    public virtual string Glyph => Typed(Type);

    /// <summary>A picture shown instead of the glyph (a site's icon); null while there is none.</summary>
    public virtual ImageSource? Image => null;

    /// <summary>Second line of the entry in the list.</summary>
    public abstract string Subtitle { get; }

    /// <summary>Texts the search looks in, besides the name and notes.</summary>
    public abstract IEnumerable<string> SearchableTexts { get; }

    /// <summary>Hides every revealed secret, as the WPF views do for every entry shown.</summary>
    public virtual void HideSecrets() { }

    [RelayCommand]
    private void Copy(string? text)
    {
        if (!string.IsNullOrEmpty(text))
            WeakReferenceMessenger.Default.Send(new CopyRequest(text));
    }

    protected static void ShowStatus(string text) => WeakReferenceMessenger.Default.Send(new StatusRequest(text));

    protected static string Typed(CredentialType type) => type switch
    {
        CredentialType.Login => "",
        CredentialType.SshKey => "",
        CredentialType.Card => "",
        CredentialType.Host => "",
        _ => ""
    };
}

public sealed partial class PasswordHistoryItem(PasswordHistoryEntry entry) : ObservableObject
{
    public string Password { get; } = entry.Password ?? "";

    public string ChangedAtText { get; } = entry.ChangedAtLocal.ToString("dd-MM-yyyy, HH:mm:ss", LocalizationManager.Instance.Culture);

    [ObservableProperty]
    public partial bool IsRevealed { get; set; }

    [RelayCommand]
    private void Copy() => WeakReferenceMessenger.Default.Send(new CopyRequest(Password));
}

/// <summary>A site login, ported from the WPF LoginViewModel.</summary>
public sealed partial class LoginEntry : EntryData
{
    private ImageSource? _image;
    private string? _imageDomain;
    private int _strengthVersion;
    private bool _readingQr;

    public LoginEntry(LoginData model, EntryViewModel entry) : base(entry)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
        History = new(model.PasswordHistory.Select(h => new PasswordHistoryItem(h)));
    }

    public LoginData Model { get; }

    public override CredentialType Type => CredentialType.Login;

    public override string Subtitle => Login;

    public override IEnumerable<string> SearchableTexts => new[] { Login, Website };

    public string Login
    {
        get => Model.LoginField.Value ?? "";
        set
        {
            if (Model.LoginField.Value == value)
                return;
            Model.LoginField.Value = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Subtitle));
        }
    }

    public string Password
    {
        get => Model.PasswordField.Value ?? "";
        set
        {
            if (Model.PasswordField.Value == value)
                return;
            Model.PasswordField.Value = value;
            OnPropertyChanged();
            if (EstimatesStrength)
                EstimateStrength();
        }
    }

    public string Website
    {
        get => Model.SiteField.Value ?? "";
        set
        {
            if (Model.SiteField.Value == value)
                return;
            Model.SiteField.Value = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasWebsite));
            OnPropertyChanged(nameof(WebsiteUri));
            OnPropertyChanged(nameof(WebsitePrefix));
            OnPropertyChanged(nameof(WebsiteHost));
            OnPropertyChanged(nameof(WebsiteSuffix));
            OnPropertyChanged(nameof(Image));
        }
    }

    [ObservableProperty]
    public partial bool IsPasswordRevealed { get; set; }

    #region Site icon

    /// <summary>The host of the website, for its icon; null when there is none.</summary>
    public string? WebsiteDomain => WebsiteMatcher.ParseEntrySite(Website.Trim(), out _)?.Host is { Length: > 0 } host ? host : null;

    public override ImageSource? Image
    {
        get
        {
            var domain = WebsiteDomain;
            if (domain != _imageDomain)
            {
                _imageDomain = domain;
                _image = null;
                if (domain is not null)
                {
                    // A cached icon comes back at once: it is returned below, without a change notification.
                    var requesting = true;
                    FavIconImages.Request(domain, image =>
                    {
                        if (_imageDomain != domain)
                            return;
                        _image = image;
                        if (!requesting)
                            OnPropertyChanged(nameof(Image));
                    });
                    requesting = false;
                }
            }
            return _image;
        }
    }

    public override string Glyph => "";

    #endregion

    #region Website

    public bool HasWebsite => !string.IsNullOrWhiteSpace(Website);

    /// <summary>The address to open: http and https only.</summary>
    public Uri? WebsiteUri => SplitWebsite().Address;

    public string WebsitePrefix => SplitWebsite().Prefix;

    public string WebsiteHost => SplitWebsite().Host;

    public string WebsiteSuffix => SplitWebsite().Suffix;

    /// <summary>The site as typed, with its host picked out; the WPF LoginViewModel.Website.</summary>
    private (string Prefix, string Host, string Suffix, Uri? Address) SplitWebsite()
    {
        var site = Website.Trim();
        var address = WebsiteMatcher.ParseEntrySite(site, out var authorityStart);
        if (address == null || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
            return (site, "", "", null);

        var authorityEnd = site.IndexOfAny(['/', '?', '#', '\\'], authorityStart);
        if (authorityEnd < 0)
            authorityEnd = site.Length;
        var authority = site.AsSpan(authorityStart, authorityEnd - authorityStart);
        var hostStart = authority.LastIndexOf('@') + 1;
        var hostAndPort = authority[hostStart..];
        var hostLength = hostAndPort.StartsWith("[", StringComparison.Ordinal)
            ? hostAndPort.IndexOf(']') + 1
            : hostAndPort.IndexOf(':');
        if (hostLength < 0)
            hostLength = hostAndPort.Length;
        hostStart += authorityStart;
        return (site[..hostStart], site.Substring(hostStart, hostLength), site[(hostStart + hostLength)..], address);
    }

    [RelayCommand]
    private async Task OpenWebsiteAsync()
    {
        if (WebsiteUri is { } address)
            await global::Windows.System.Launcher.LaunchUriAsync(address);
    }

    #endregion

    #region Password strength (editor)

    /// <summary>Set on drafts: the editor shows the strength of the password.</summary>
    public bool EstimatesStrength
    {
        get;
        set
        {
            field = value;
            if (value)
                EstimateStrength();
        }
    }

    private PasswordStrength _strength = PasswordStrength.Empty;

    public bool HasStrength => _strength != PasswordStrength.Empty;
    public string StrengthText => HasStrength ? L.Get($"PasswordStrength{_strength}") : "";
    public double StrengthValue => _strength == PasswordStrength.NotRated ? 0 : (int)_strength;
    public bool StrengthIsWeak => _strength is PasswordStrength.VeryWeak or PasswordStrength.Weak;
    public bool StrengthIsFair => _strength == PasswordStrength.Fair;

    /// <summary>250 ms after the last change, off the UI thread, as the WPF meter does.</summary>
    private async void EstimateStrength()
    {
        var version = ++_strengthVersion;
        if (Password.Length == 0)
        {
            SetStrength(PasswordStrength.Empty);
            return;
        }

        await Task.Delay(250);
        if (version != _strengthVersion)
            return;
        PasswordStrength strength;
        try
        {
            var password = Password;
            strength = await Task.Run(() => PasswordStrengthEstimator.Evaluate(password));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException)
        {
            // An advisory estimate must not stop saving; nothing is logged about a password.
            strength = PasswordStrength.Empty;
        }
        if (version == _strengthVersion)
            SetStrength(strength);
    }

    private void SetStrength(PasswordStrength strength)
    {
        _strength = strength;
        OnPropertyChanged(nameof(HasStrength));
        OnPropertyChanged(nameof(StrengthText));
        OnPropertyChanged(nameof(StrengthValue));
        OnPropertyChanged(nameof(StrengthIsWeak));
        OnPropertyChanged(nameof(StrengthIsFair));
    }

    #endregion

    #region History

    public ObservableCollection<PasswordHistoryItem> History { get; }

    public bool HasHistory => History.Count > 0;

    public string HistoryTitle => $"{L.Get("PasswordHistory")} ({History.Count})";

    #endregion

    #region TOTP

    public TotpConfiguration? Totp => Model.Totp;

    public bool HasTotp => Totp is not null;

    public double TotpPeriod => Totp?.PeriodSeconds ?? 30;

    [ObservableProperty]
    public partial string TotpCode { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotpIsEnding))]
    public partial double TotpSeconds { get; set; }

    /// <summary>The last five seconds: the countdown turns red.</summary>
    public bool TotpIsEnding => TotpSeconds is > 0 and <= 5;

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
        if (Totp is { } totp && TotpService.TryGetCode(totp, DateTime.UtcNow, out var code, out _))
            CopyCommand.Execute(code);
    }

    // Editing: as the WPF LoginViewModel.

    /// <summary>Editor only: a new secret or otpauth:// link.</summary>
    [ObservableProperty]
    public partial string TotpSetup { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCurrentTotp), nameof(ShowTotpSetup))]
    public partial bool RemoveTotp { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCurrentTotp), nameof(ShowTotpSetup))]
    public partial bool ReplaceTotp { get; set; }

    public bool ShowCurrentTotp => Totp != null && !RemoveTotp && !ReplaceTotp;

    public bool ShowTotpSetup => !RemoveTotp && (Totp == null || ReplaceTotp);

    [ObservableProperty]
    public partial bool HasInvalidTotp { get; set; }

    /// <summary>The result of reading a QR code from the clipboard.</summary>
    [ObservableProperty]
    public partial string TotpQrStatus { get; set; } = "";

    partial void OnTotpSetupChanged(string value)
    {
        HasInvalidTotp = false;
        TotpQrStatus = "";
    }

    partial void OnRemoveTotpChanged(bool value) => HasInvalidTotp = false;

    [RelayCommand]
    private void RemoveCurrentTotp() => RemoveTotp = true;

    [RelayCommand]
    private void ReplaceCurrentTotp() => ReplaceTotp = true;

    [RelayCommand]
    private void UndoRemoveTotp() => RemoveTotp = false;

    /// <summary>The TOTP setup the editor asks for. False when the entered setup cannot be read.</summary>
    internal bool TryGetEditedTotp(out TotpConfiguration? totp)
    {
        totp = Model.Totp;
        if (RemoveTotp)
        {
            totp = null;
            return true;
        }

        if (ShowTotpSetup && (ReplaceTotp || !string.IsNullOrWhiteSpace(TotpSetup)))
            return TotpService.TryParse(TotpSetup ?? string.Empty, out totp);
        return true;
    }

    internal void SetTotp(TotpConfiguration? totp)
    {
        Model.Totp = totp;
        OnPropertyChanged(nameof(Totp));
        OnPropertyChanged(nameof(HasTotp));
        OnPropertyChanged(nameof(TotpPeriod));
        OnPropertyChanged(nameof(ShowCurrentTotp));
        OnPropertyChanged(nameof(ShowTotpSetup));
    }

    /// <summary>Reads an otpauth:// QR code from an image on the clipboard into the setup field.</summary>
    [RelayCommand]
    private async Task PasteTotpQrAsync()
    {
        if (_readingQr || RemoveTotp)
            return;

        var previous = TotpSetup;
        _readingQr = true;
        try
        {
            var content = Clipboard.GetContent();
            if (!content.Contains(StandardDataFormats.Bitmap))
            {
                TotpQrStatus = L.Get("NoTotpQrImage");
                return;
            }

            var reference = await content.GetBitmapAsync();
            using var stream = await reference.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            var width = (int)decoder.PixelWidth;
            var height = (int)decoder.PixelHeight;
            string? link = null;
            if ((long)width * height <= TotpQrReader.MaxPixels)
            {
                var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                    new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
                var bgra = pixels.DetachPixelData();
                link = await Task.Run(() => TotpQrReader.ReadSetupLink(bgra, width, height));
            }

            if (TotpSetup != previous || RemoveTotp)
                return;
            if (link != null)
                TotpSetup = link;
            TotpQrStatus = L.Get(link != null ? "TotpQrImported" : "InvalidTotpQr");
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            TotpQrStatus = L.Get("InvalidTotpQr");
        }
        finally
        {
            _readingQr = false;
        }
    }

    #endregion

    public override void HideSecrets()
    {
        foreach (var item in History)
            item.IsRevealed = false;
    }
}

/// <summary>A payment card, ported from the WPF CardViewModel.</summary>
public sealed partial class CardEntry(CardData model, EntryViewModel entry) : EntryData(entry)
{
    public CardData Model { get; } = model ?? throw new ArgumentNullException(nameof(model));

    public override CredentialType Type => CredentialType.Card;

    // The list shows the network as a badge, so the subtitle is just the end of the number.
    public override string Subtitle => CardNumbers.Mask(Number) ?? "";

    // Only the last digits are searchable, as they are what the list shows.
    public override IEnumerable<string> SearchableTexts => new[] { Holder, CardNumbers.Mask(Number) ?? "", BrandName };

    public string Number
    {
        get => Model.Number ?? "";
        set
        {
            if (Set(Model.Number, value, v => Model.Number = v))
                Changed(nameof(FormattedNumber), nameof(MaskedNumber), nameof(NumberDigits), nameof(DetectedBrand),
                    nameof(HasNumber), nameof(IsNumberSuspicious), nameof(Subtitle));
        }
    }

    public string Holder
    {
        get => Model.Holder ?? "";
        set
        {
            if (Set(Model.Holder, value, v => Model.Holder = v))
                Changed(nameof(HasHolder));
        }
    }

    public string Expiry
    {
        get => Model.Expiry ?? "";
        set
        {
            if (Set(Model.Expiry, value, v => Model.Expiry = v))
                Changed(nameof(HasExpiry), nameof(IsExpiryInvalid), nameof(IsExpired));
        }
    }

    public string Cvv
    {
        get => Model.Cvv ?? "";
        set
        {
            if (Set(Model.Cvv, value, v => Model.Cvv = v))
                Changed(nameof(HasCvv));
        }
    }

    public string Pin
    {
        get => Model.Pin ?? "";
        set
        {
            if (Set(Model.Pin, value, v => Model.Pin = v))
                Changed(nameof(HasPin));
        }
    }

    [ObservableProperty]
    public partial bool IsNumberRevealed { get; set; }

    [ObservableProperty]
    public partial bool IsCvvRevealed { get; set; }

    [ObservableProperty]
    public partial bool IsPinRevealed { get; set; }

    public bool HasNumber => !string.IsNullOrWhiteSpace(Number);
    public bool HasHolder => !string.IsNullOrWhiteSpace(Holder);
    public bool HasExpiry => !string.IsNullOrWhiteSpace(Expiry);
    public bool HasCvv => !string.IsNullOrEmpty(Cvv);
    public bool HasPin => !string.IsNullOrEmpty(Pin);

    /// <summary>The number grouped as printed on the card.</summary>
    public string FormattedNumber => CardNumbers.Format(Number) ?? "";

    /// <summary>The grouped number with every digit but the last four hidden.</summary>
    public string MaskedNumber => CardNumbers.MaskAllButLast4(Number) ?? new string(CardNumbers.MaskChar, 4);

    /// <summary>What "copy number" puts on the clipboard: digits only, which payment forms accept.</summary>
    public string NumberDigits => CardNumbers.Digits(Number) ?? Number;

    /// <summary>A number was entered but fails the Luhn check: likely a typo. Saving is still allowed.</summary>
    public bool IsNumberSuspicious => HasNumber && !CardNumbers.IsValid(Number);

    /// <summary>Something other than a complete MM/YY was entered.</summary>
    public bool IsExpiryInvalid => HasExpiry && !CardNumbers.TryParseExpiry(Expiry, out _, out _);

    public bool IsExpired => CardNumbers.IsExpired(Expiry, DateTime.Today);

    public sealed record BrandOption(CardBrand Brand, string Name)
    {
        public override string ToString() => Name;
    }

    /// <summary>The networks the user can choose from.</summary>
    public IReadOnlyList<BrandOption> BrandOptions { get; } = new[]
    {
        CardBrand.Visa, CardBrand.Mastercard, CardBrand.Mir, CardBrand.AmericanExpress, CardBrand.UnionPay,
        CardBrand.Jcb, CardBrand.Maestro, CardBrand.Discover, CardBrand.Other,
    }.Select(brand => new BrandOption(brand, GetBrandName(brand) ?? "")).ToArray();

    public CardBrand DetectedBrand => CardNumbers.GetBrand(Number);

    /// <summary>The network shown: the user's choice, otherwise the one detected from the number.</summary>
    public CardBrand Brand => Model.Brand ?? DetectedBrand;

    public bool IsBrandChosen => Model.Brand != null;

    /// <summary>The network selected in the editor. Choosing one stores it; it no longer follows the number.</summary>
    public BrandOption SelectedBrand
    {
        get
        {
            var brand = Brand == CardBrand.Unknown ? CardBrand.Other : Brand;
            return BrandOptions.FirstOrDefault(o => o.Brand == brand) ?? BrandOptions[^1];
        }
        set
        {
            if (value is null || value.Brand == SelectedBrand.Brand)
                return;
            Model.Brand = value.Brand;
            OnBrandChanged();
        }
    }

    [RelayCommand]
    private void DetectBrand()
    {
        if (Model.Brand == null)
            return;
        Model.Brand = null;
        OnBrandChanged();
    }

    public string BrandName => GetBrandName(Brand) ?? "";

    /// <summary>Short brand mark on the card badge.</summary>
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

    public static string? GetBrandName(CardBrand brand) => brand switch
    {
        CardBrand.Visa => "Visa",
        CardBrand.Mastercard => "Mastercard",
        CardBrand.Mir => "Mir",
        CardBrand.AmericanExpress => "American Express",
        CardBrand.UnionPay => "UnionPay",
        CardBrand.Jcb => "JCB",
        CardBrand.Maestro => "Maestro",
        CardBrand.Discover => "Discover",
        CardBrand.Other => L.Get("CardBrandOther"),
        _ => null
    };

    /// <summary>Where the network shown comes from, under the picker in the editor.</summary>
    public string BrandHint => L.Get(IsBrandChosen ? "CardBrandChosen"
        : !HasNumber ? "CardBrandFromNumber"
        : DetectedBrand == CardBrand.Unknown ? "CardBrandNotDetected"
        : "CardBrandDetected");

    private void OnBrandChanged() =>
        Changed(nameof(Brand), nameof(BrandName), nameof(BrandShort), nameof(SelectedBrand), nameof(IsBrandChosen), nameof(BrandHint));

    public override void HideSecrets() => IsNumberRevealed = IsCvvRevealed = IsPinRevealed = false;

    private bool Set(string? current, string? value, Action<string?> assign, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (current == value)
            return false;
        assign(value);
        OnPropertyChanged(name);
        return true;
    }

    private void Changed(params string[] names)
    {
        foreach (var name in names)
            OnPropertyChanged(name);
        // The shown network follows the number until the user chooses one.
        if (names.Contains(nameof(DetectedBrand)) && Model.Brand == null)
            OnBrandChanged();
    }
}

/// <summary>An SSH server, ported from the WPF HostViewModel.</summary>
public sealed partial class HostEntry(HostData model, EntryViewModel entry) : EntryData(entry)
{
    private string? _portText;

    public HostData Model { get; } = model ?? throw new ArgumentNullException(nameof(model));

    public override CredentialType Type => CredentialType.Host;

    public override string Subtitle => !HasHostname ? ""
        : Port == HostData.DefaultPort ? Destination
        : $"{Destination}:{Port}";

    public override IEnumerable<string> SearchableTexts => new[] { Hostname, Username };

    public string Hostname
    {
        get => Model.Hostname ?? "";
        set
        {
            if (Set(Model.Hostname, value, v => Model.Hostname = v))
                Changed(nameof(HasHostname), nameof(Destination), nameof(Subtitle));
        }
    }

    public string Username
    {
        get => Model.Username ?? "";
        set
        {
            if (Set(Model.Username, value, v => Model.Username = v))
                Changed(nameof(HasUsername), nameof(Destination), nameof(Subtitle));
        }
    }

    /// <summary>
    /// The port as typed in the editor. Empty means the default port; text that is not a valid port
    /// keeps the stored port and shows <see cref="IsPortInvalid"/>.
    /// </summary>
    public string PortText
    {
        get => _portText ?? Model.Port?.ToString(CultureInfo.InvariantCulture) ?? "";
        set
        {
            if (_portText == value)
                return;
            _portText = value;
            var text = value?.Trim();
            if (string.IsNullOrEmpty(text))
                Model.Port = null;
            else if (TryParsePort(text, out var port))
                Model.Port = port == HostData.DefaultPort ? null : port;
            Changed(nameof(PortText), nameof(Port), nameof(PortDisplay), nameof(IsPortInvalid), nameof(Subtitle));
        }
    }

    public int Port => Model.Port ?? HostData.DefaultPort;

    public string PortDisplay => Port.ToString(CultureInfo.InvariantCulture);

    public bool IsPortInvalid => !string.IsNullOrWhiteSpace(_portText) && !TryParsePort(_portText.Trim(), out _);

    public Guid? SshKeyId => Model.SshKeyId;

    /// <summary>The SSH keys the host can use, the first being "no key"; set by the list.</summary>
    public IReadOnlyList<SshKeyOption> SshKeyOptions
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SshKey));
        }
    } = new[] { SshKeyOption.None };

    /// <summary>The linked key; "not found" when its entry is gone.</summary>
    public SshKeyOption SshKey
    {
        get => SshKeyId is not { } id ? SshKeyOption.None
            : SshKeyOptions.FirstOrDefault(o => o.Id == id) ?? SshKeyOption.Missing(id);
        set
        {
            if (value is null || value.IsMissing || Model.SshKeyId == value.Id)
                return;
            Model.SshKeyId = value.Id;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSshKey));
        }
    }

    public bool HasHostname => !string.IsNullOrWhiteSpace(Hostname);
    public bool HasUsername => !string.IsNullOrWhiteSpace(Username);
    public bool HasSshKey => SshKeyId.HasValue;

    /// <summary><c>user@host</c>, or just the host when there is no user.</summary>
    public string Destination => HasUsername ? $"{Username}@{Hostname}" : Hostname;

    [RelayCommand]
    private void CopySshCommand() => Entry.Owner?.CopySshCommand(this);

    [RelayCommand]
    private void ConnectSsh() => Entry.Owner?.ConnectSsh(this);

    private static bool TryParsePort(string text, out int port) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is > 0 and <= 65535;

    private bool Set(string? current, string? value, Action<string?> assign, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value))
            value = null;
        if (current == value)
            return false;
        assign(value);
        OnPropertyChanged(name);
        return true;
    }

    private void Changed(params string[] names)
    {
        foreach (var name in names)
            OnPropertyChanged(name);
    }
}

/// <summary>An SSH key entry a host can sign in with.</summary>
public sealed record SshKeyOption(Guid? Id, string Name, string? KeyType, bool IsMissing = false)
{
    public static SshKeyOption None => new(null, L.Get("NoSshKey"), null);

    public static SshKeyOption Missing(Guid id) => new(id, L.Get("SshKeyNotFound"), null, IsMissing: true);

    public bool HasKeyType => !string.IsNullOrEmpty(KeyType);

    public override string ToString() => Name;
}

/// <summary>An SSH key, ported from the WPF SshKeyViewModel.</summary>
public sealed partial class SshKeyEntry(SshKeyData model, EntryViewModel entry) : EntryData(entry)
{
    public SshKeyData Model { get; } = model ?? throw new ArgumentNullException(nameof(model));

    public override CredentialType Type => CredentialType.SshKey;

    public override string Subtitle => KeyType;

    public override IEnumerable<string> SearchableTexts => new[] { PublicKey };

    public string PrivateKey
    {
        get => Model.PrivateKey ?? "";
        set
        {
            if (Model.PrivateKey == value)
                return;
            // Keep the public key in step with the private one, unless the user entered a different one.
            var followsPrivateKey = !HasPublicKey ||
                (SshKeys.TryGetPublicKey(Model.PrivateKey, out var previous) && SameKey(previous, Model.PublicKey));
            Model.PrivateKey = value;
            OnPropertyChanged();
            if (followsPrivateKey && SshKeys.TryGetPublicKey(value, out var derived) && !SameKey(derived, PublicKey))
                PublicKey = derived;
            OnPropertyChanged(nameof(HasPrivateKey));
            OnPropertyChanged(nameof(IsEncrypted));
        }
    }

    public string PublicKey
    {
        get => Model.PublicKey ?? "";
        set
        {
            if (Model.PublicKey == value)
                return;
            Model.PublicKey = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasPublicKey));
            OnPropertyChanged(nameof(KeyType));
            OnPropertyChanged(nameof(Fingerprint));
            OnPropertyChanged(nameof(FingerprintText));
            OnPropertyChanged(nameof(HasKeyInfo));
            OnPropertyChanged(nameof(Subtitle));
        }
    }

    public string Passphrase
    {
        get => Model.Passphrase ?? "";
        set
        {
            if (Model.Passphrase == value)
                return;
            Model.Passphrase = string.IsNullOrEmpty(value) ? null : value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasPassphrase));
        }
    }

    [ObservableProperty]
    public partial bool IsPrivateKeyRevealed { get; set; }

    [ObservableProperty]
    public partial bool IsPassphraseRevealed { get; set; }

    /// <summary>The result of importing a key file in the editor.</summary>
    [ObservableProperty]
    public partial string KeyStatus { get; set; } = "";

    public bool HasPrivateKey => !string.IsNullOrWhiteSpace(PrivateKey);
    public bool HasPublicKey => !string.IsNullOrWhiteSpace(PublicKey);
    public bool HasPassphrase => !string.IsNullOrEmpty(Passphrase);
    public bool IsEncrypted => SshKeys.IsEncrypted(PrivateKey);

    private (string KeyType, string Fingerprint)? KeyInfo =>
        SshKeys.TryParsePublicKey(PublicKey, out var keyType, out var fingerprint, out _) ? (keyType, fingerprint) : null;

    public string KeyType => KeyInfo?.KeyType ?? "";
    public string Fingerprint => KeyInfo?.Fingerprint ?? "";
    public bool HasKeyInfo => KeyInfo != null;
    public string FingerprintText => HasKeyInfo ? $"{Fingerprint} ({KeyType})" : "";

    /// <summary>Saves the private key to a file, as OpenSSH expects it.</summary>
    [RelayCommand]
    private async Task SavePrivateKeyAsync()
    {
        if (!HasPrivateKey)
            return;

        var fileName = KeyType switch
        {
            "ssh-ed25519" => "id_ed25519",
            "ssh-rsa" => "id_rsa",
            var type when type.StartsWith("ecdsa-", StringComparison.Ordinal) => "id_ecdsa",
            _ => "id_key"
        };
        var picker = new FileSavePicker { SuggestedFileName = fileName, SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeChoices.Add(L.Get("SshKey"), [".key", ".pem"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current.Window.Handle);
        if (await picker.PickSaveFileAsync() is not { } file)
            return;

        try
        {
            // OpenSSH rejects keys with CRLF line endings or without a final newline.
            await File.WriteAllTextAsync(file.Path, SshKeys.NormalizePrivateKey(PrivateKey), new UTF8Encoding(false));
            ShowStatus(L.Get("PrivateKeySaved"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await App.Current.Window.Dialogs.MessageAsync(L.Get("SavePrivateKey"), ex.Message);
        }
    }

    /// <summary>Editor: reads a key file, with its .pub next to it; the entry takes the file name when it has none.</summary>
    [RelayCommand]
    private async Task ImportKeyAsync()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current.Window.Handle);
        if (await picker.PickSingleFileAsync() is not StorageFile file)
            return;

        try
        {
            if (!SshKeyFiles.TryReadKeyPair(file.Path, out var privateKey, out var publicKey, out var name))
            {
                KeyStatus = L.Get("InvalidSshKeyFile");
                return;
            }

            // The public key goes last: setting the private key may replace it with one without a comment.
            if (privateKey != null)
                PrivateKey = privateKey;
            if (publicKey != null)
                PublicKey = publicKey;
            if (!Entry.HasName)
                Entry.Name = name;
            KeyStatus = "";
        }
        catch (InvalidDataException)
        {
            KeyStatus = L.Get("SshKeyFileTooLarge");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            KeyStatus = L.Get("InvalidSshKeyFile");
        }
    }

    /// <summary>Editor: a new Ed25519 key, when the entry has none.</summary>
    [RelayCommand]
    private void GenerateKey()
    {
        if (HasPrivateKey)
            return;
        // Same default comment as ssh-keygen.
        var (privateKey, publicKey) = SshKeys.GenerateEd25519($"{Environment.UserName}@{Environment.MachineName}");
        PrivateKey = privateKey;
        PublicKey = publicKey;
        Passphrase = "";
        KeyStatus = "";
    }

    public override void HideSecrets() => IsPrivateKeyRevealed = IsPassphraseRevealed = false;

    /// <summary>Same key data; the comment after it does not matter.</summary>
    private static bool SameKey(string? first, string? second)
    {
        static string? KeyPart(string? line)
        {
            var parts = line?.Trim().Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
            return parts is { Length: >= 2 } ? parts[0] + " " + parts[1] : line?.Trim();
        }

        return KeyPart(first) == KeyPart(second);
    }
}
