using AsyncKeyedLock;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Erapkey.Core.Localization;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erapkey.AvaloniaClient;

/// <summary>A sidebar row: all entries, a category, a password group, or a section header.</summary>
public sealed record NavItem(string Title, Geometry? Icon, CredentialType? Type = null, Guid? GroupId = null, bool IsHeader = false);

public sealed record EntryRow(Guid Id, string Name, string Subtitle, CredentialType Type, Guid? GroupId)
{
    public Geometry Icon => ShellWindow.TypeIcon(Type);
}

public partial class ShellWindow : Window
{
    private readonly string _directory;
    private readonly string _vaultPath;
    private readonly CredentialsCryptoService _vault;
    private readonly DispatcherTimer _totpTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _bannerTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private NavItem[] _navigation = [];
    private EntryRow[] _allRows = [];
    private NavItem? _filter;
    private TotpConfiguration? _totp;
    private bool _busy, _unlocked, _allowClose, _editing, _refreshing;
    private Guid? _selectedId, _editId;

    public ShellWindow() : this(PreviewDirectory()) { }

    private static string PreviewDirectory()
    {
        var data = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(data))
            data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return Path.Combine(data, "Erapkey.Avalonia.Preview");
    }

    internal ShellWindow(string directory)
    {
        _directory = directory;
        _vaultPath = Path.Combine(directory, "erapkey.dat");
        _vault = new CredentialsCryptoService(NullLogger<CredentialsCryptoService>.Instance, new CryptoService(),
            new AsyncKeyedLocker<string>(), null, _vaultPath, Path.Combine(directory, "Backups"));
        InitializeComponent();

        // Section headers sit in the same list as the rows, so one item is selected in the whole sidebar.
        Navigation.ContainerPrepared += (_, e) => e.Container.IsEnabled = !_navigation[e.Index].IsHeader;
        Navigation.SelectionChanged += (_, _) => ChangeFilter(Navigation.SelectedItem as NavItem);
        Search.TextChanged += (_, _) => FilterRows();
        Entries.SelectionChanged += (_, _) => SelectRow();
        Add.Click += (_, _) => BeginEditor(createNew: true);
        Edit.Click += (_, _) => BeginEditor(createNew: false);
        Cancel.Click += (_, _) => FinishEditor();
        Save.Click += async (_, _) => await SaveEntryAsync();
        UnlockButton.Click += async (_, _) => await UnlockAsync();
        LockButton.Click += async (_, _) => await LockAsync();
        CopyAccount.Click += async (_, _) => await CopyAsync(Find(_selectedId)?.Login?.LoginField.Value);
        CopyPassword.Click += async (_, _) => await CopyAsync(Find(_selectedId)?.Login?.PasswordField.Value);
        CopyTotp.Click += async (_, _) => await CopyAsync(TotpCode.Text?.Replace(" ", ""));
        PropertyChanged += (_, change) =>
        {
            if (change.Property == ActualTransparencyLevelProperty) UpdateBackdrop();
        };
        UpdateBackdrop();
        _totpTimer.Tick += (_, _) => RefreshTotp();
        _bannerTimer.Tick += (_, _) => { _bannerTimer.Stop(); StatusBanner.IsVisible = false; };
        Closed += (_, _) => { _totpTimer.Stop(); _bannerTimer.Stop(); };
        Opened += (_, _) => Master.Focus();
        Closing += async (_, e) =>
        {
            if (_allowClose) return;
            if (_busy) { e.Cancel = true; return; }
            if (!_unlocked) return;
            e.Cancel = true;
            if (await LockAsync()) { _allowClose = true; Close(); }
        };
        ShowLocked();
    }

    private static string Tr(string key) => LocalizationManager.Instance[key];

    // The theme background is drawn only where Mica is not in effect (Windows 10, transparency off, other platforms).
    private void UpdateBackdrop() => Classes.Set("solid", ActualTransparencyLevel != WindowTransparencyLevel.Mica);

    internal static Geometry TypeIcon(CredentialType type) => type switch
    {
        CredentialType.Login => Icons.Globe,
        CredentialType.SshKey => Icons.Terminal,
        CredentialType.Card => Icons.Card,
        CredentialType.Host => Icons.Host,
        _ => Icons.Key,
    };

    private async Task UnlockAsync()
    {
        if (_busy || _unlocked) return;
        var isNew = !File.Exists(_vaultPath);
        var password = Master.Text ?? "";
        if (password.Length == 0 || isNew && password.Length < 8)
        {
            UnlockStatus.Text = isNew ? "Use at least eight characters." : "Enter the master password.";
            return;
        }
        if (isNew && !string.Equals(password, ConfirmMaster.Text, StringComparison.Ordinal))
        {
            UnlockStatus.Text = "The passwords don’t match.";
            return;
        }
        Master.Text = ConfirmMaster.Text = "";
        SetBusy(true);
        UnlockStatus.Text = isNew ? "Creating vault…" : "Unlocking…";
        try
        {
            Directory.CreateDirectory(_directory);
            var outcome = await _vault.LoadCredentialsAsync(password, allowCreate: isNew);
            if (outcome != CredentialLoadResult.Loaded)
            {
                UnlockStatus.Text = outcome == CredentialLoadResult.NewerVersion
                    ? "This vault needs a newer version of Erapkey." : "Could not unlock this vault. Check the password and try again.";
                Master.Focus();
                return;
            }

            _unlocked = true;
            UnlockStatus.Text = "";
            UnlockPane.IsVisible = false;
            Workspace.IsVisible = true;
            BuildNavigation();
            LoadRows();
            Search.Focus();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            UnlockStatus.Text = "Could not access the separate preview vault.";
        }
        finally { SetBusy(false); }
    }

    private async Task<bool> LockAsync()
    {
        if (!_unlocked || _busy) return false;
        SetBusy(true);
        try
        {
            await _vault.LockAsync();
            ShowLocked();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowBanner("Could not lock the vault.");
            return false;
        }
        finally { SetBusy(false); }
    }

    private void ShowLocked()
    {
        _unlocked = false;
        Workspace.IsVisible = false;
        UnlockPane.IsVisible = true;
        _allRows = [];
        _refreshing = true;
        Entries.ItemsSource = null;
        Navigation.ItemsSource = null;
        _refreshing = false;
        Search.Text = Master.Text = ConfirmMaster.Text = "";
        ClearEditFields();
        Account.Text = PasswordView.Text = Website.Text = Notes.Text = ItemName.Text = "";
        Reveal.IsChecked = false;
        _selectedId = _editId = null;
        _editing = false;
        SetEditing(false);
        DetailCard.IsVisible = false;
        SetTotp(null);
        var isNew = !File.Exists(_vaultPath);
        UnlockTitle.Text = isNew ? "Create a test vault" : "Unlock vault";
        UnlockHint.Text = isNew
            ? "Try the new interface in a separate vault. Don’t use real passwords in this preview."
            : "Open your preview vault with its master password.";
        ConfirmMaster.IsVisible = isNew;
        UnlockButton.Content = isNew ? "Create vault" : "Unlock";
        UnlockStatus.Text = "";
        Master.Focus();
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Workspace.IsEnabled = UnlockPane.IsEnabled = !busy;
    }

    private Credential? Find(Guid? id) => id.HasValue ? _vault.Credentials.FirstOrDefault(x => x.Id == id.Value) : null;

    private void BuildNavigation()
    {
        var items = new List<NavItem>
        {
            new(Tr("AllPasswords"), Icons.All),
            new(Tr("Categories"), null, IsHeader: true),
            new(Tr("CategoryLogins"), Icons.Key, CredentialType.Login),
            new(Tr("CategorySshKeys"), Icons.Terminal, CredentialType.SshKey),
            new(Tr("CategoryCards"), Icons.Card, CredentialType.Card),
            new(Tr("CategoryHosts"), Icons.Host, CredentialType.Host),
        };
        var groups = _vault.PasswordGroups;
        if (groups.Count > 0)
        {
            items.Add(new(Tr("PasswordGroups"), null, IsHeader: true));
            items.AddRange(groups.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => new NavItem(g.Name, Icons.Folder, GroupId: g.Id)));
        }
        _navigation = [.. items];
        _filter = _navigation[0];
        _refreshing = true;
        Navigation.ItemsSource = _navigation;
        Navigation.SelectedItem = _filter;
        _refreshing = false;
    }

    private void LoadRows()
    {
        _allRows = _vault.Credentials
            .Select(c => new EntryRow(c.Id, DisplayName(c), Subtitle(c), c.Type, _vault.GetGroupId(c.Id)))
            .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        FilterRows();
    }

    private static string DisplayName(Credential c) => string.IsNullOrWhiteSpace(c.NameField.Value) ? "—" : c.NameField.Value;

    private static string Subtitle(Credential c)
    {
        var text = c.Type switch
        {
            CredentialType.Login => c.Login?.LoginField.Value,
            CredentialType.Card when c.Card?.Number is { Length: >= 4 } number => "•••• " + number[^4..],
            CredentialType.Host when c.Host is { } host => string.IsNullOrWhiteSpace(host.Username) ? host.Hostname : $"{host.Username}@{host.Hostname}",
            _ => null,
        };
        return string.IsNullOrWhiteSpace(text) ? "—" : text;
    }

    private void ChangeFilter(NavItem? item)
    {
        if (_refreshing || item is null || item == _filter) return;
        if (item.IsHeader)
        {
            _refreshing = true;
            Navigation.SelectedItem = _filter;
            _refreshing = false;
            return;
        }
        _filter = item;
        FilterRows();
    }

    private void FilterRows()
    {
        if (!_unlocked || _refreshing || _filter is null) return;
        var needle = Search.Text?.Trim() ?? "";
        var rows = _allRows.Where(x =>
            (_filter.Type is not { } type || type == x.Type) &&
            (_filter.GroupId is not { } group || group == x.GroupId) &&
            (needle.Length == 0 || x.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                x.Subtitle.Contains(needle, StringComparison.OrdinalIgnoreCase))).ToArray();
        ListTitle.Text = _filter.Title;
        NoItems.IsVisible = rows.Length == 0;
        var selected = rows.FirstOrDefault(x => x.Id == _selectedId) ?? rows.FirstOrDefault();
        _refreshing = true;
        Entries.ItemsSource = rows;
        Entries.SelectedItem = selected;
        _refreshing = false;
        _selectedId = selected?.Id;
        if (!_editing) ShowCard();
    }

    private void SelectRow()
    {
        if (_refreshing || !_unlocked || _editing) return;
        _selectedId = (Entries.SelectedItem as EntryRow)?.Id;
        Reveal.IsChecked = false;
        ShowCard();
    }

    private void ShowCard()
    {
        var c = Find(_selectedId);
        DetailCard.IsVisible = c is not null || _editing;
        SetTotp(c is not null && !_editing ? c.Login?.Totp : null);
        if (c is null || _editing) return;
        ItemName.Text = DisplayName(c);
        DetailIcon.Data = TypeIcon(c.Type);
        var isLogin = c.Type == CredentialType.Login;
        Edit.IsVisible = LoginFields.IsVisible = isLogin;
        Account.Text = c.Login?.LoginField.Value ?? "";
        PasswordView.Text = c.Login?.PasswordField.Value ?? "";
        Website.Text = c.Login?.SiteField.Value ?? "";
        WebsitePanel.IsVisible = !string.IsNullOrWhiteSpace(Website.Text);
        Notes.Text = c.OtherField.Value;
        NotesPanel.IsVisible = !string.IsNullOrWhiteSpace(Notes.Text);
        Modified.Text = FormatDate("ModifiedFormatted", c.LastModifiedTime);
        Created.Text = FormatDate("CreatedFormatted", c.CreationTime);
    }

    private static string FormatDate(string key, DateTime value) => value == default
        ? "" : string.Format(LocalizationManager.Instance.Culture, Tr(key), value.ToLocalTime());

    private void SetTotp(TotpConfiguration? configuration)
    {
        _totp = configuration;
        _totpTimer.Stop();
        RefreshTotp();
        if (TotpPanel.IsVisible) _totpTimer.Start();
    }

    private void RefreshTotp()
    {
        var code = "";
        var seconds = 0;
        var available = _totp is not null && TotpService.TryGetCode(_totp, DateTime.UtcNow, out code, out seconds);
        TotpPanel.IsVisible = available;
        TotpCode.Text = available && code.Length == 6 ? code.Insert(3, " ") : code;
        TotpSeconds.Text = available ? $"{seconds} s" : "";
    }

    private async Task CopyAsync(string? text)
    {
        if (string.IsNullOrEmpty(text) || Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(text);
        ShowBanner(Tr("TextCopied"));
    }

    private void ShowBanner(string text)
    {
        StatusText.Text = text;
        StatusBanner.IsVisible = true;
        _bannerTimer.Stop();
        _bannerTimer.Start();
    }

    private void BeginEditor(bool createNew)
    {
        if (_busy || !_unlocked || _editing) return;
        var c = createNew ? null : Find(_selectedId);
        if (!createNew && c?.Type != CredentialType.Login) return;
        _editing = true;
        _editId = c?.Id;
        NameInput.Text = c?.NameField.Value ?? "";
        AccountInput.Text = c?.Login.LoginField.Value ?? "";
        PasswordInput.Text = c?.Login.PasswordField.Value ?? "";
        WebsiteInput.Text = c?.Login.SiteField.Value ?? "";
        NotesInput.Text = c?.OtherField.Value ?? "";
        DetailIcon.Data = Icons.Globe;
        SetDetailStatus("");
        SetEditing(true);
        ShowCard();
        NameInput.Focus();
    }

    private void SetEditing(bool editing)
    {
        ItemName.IsVisible = Edit.IsVisible = ViewPanel.IsVisible = !editing;
        NameInput.IsVisible = EditorPanel.IsVisible = EditorFooter.IsVisible = editing;
        ListPane.IsEnabled = Navigation.IsEnabled = !editing;
    }

    private async Task SaveEntryAsync()
    {
        if (!_editing || _busy) return;
        var name = NameInput.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name)) { SetDetailStatus("Enter a name for this login."); NameInput.Focus(); return; }
        var c = Find(_editId)?.Clone() ?? Credential.CreateNew(CredentialType.Login);
        c.NameField.Value = name;
        c.Login.LoginField.Value = AccountInput.Text?.Trim() ?? "";
        c.Login.PasswordField.Value = PasswordInput.Text ?? "";
        c.Login.SiteField.Value = WebsiteInput.Text?.Trim() ?? "";
        c.OtherField.Value = NotesInput.Text ?? "";
        c.LastModifiedTime = DateTime.UtcNow;
        SetBusy(true);
        try
        {
            if (_editId.HasValue) await _vault.EditCredential(c);
            else await _vault.AddCredential(c);
            _selectedId = c.Id;
            // A new login has no group: show it under all entries if the current filter would hide it.
            if (_filter is { GroupId: not null } or { Type: not null and not CredentialType.Login })
            {
                _filter = _navigation[0];
                _refreshing = true;
                Navigation.SelectedItem = _filter;
                _refreshing = false;
            }
            Search.Text = "";
            FinishEditor();
            LoadRows();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetDetailStatus("Could not save this login. The editor is still open.");
        }
        finally { SetBusy(false); }
    }

    private void FinishEditor()
    {
        ClearEditFields();
        _editId = null;
        _editing = false;
        SetDetailStatus("");
        SetEditing(false);
        ShowCard();
    }

    private void ClearEditFields() =>
        NameInput.Text = AccountInput.Text = PasswordInput.Text = WebsiteInput.Text = NotesInput.Text = "";

    private void SetDetailStatus(string status)
    {
        DetailStatus.Text = status;
        DetailStatus.IsVisible = status.Length != 0;
    }
}
