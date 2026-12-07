using AsyncKeyedLock;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erapkey.AvaloniaClient;

public sealed record EntryRow(Guid Id, string Name, string Subtitle, CredentialType Type, IBrush Accent)
{
    public string Initial => Name.Length == 0 ? "?" : System.Globalization.StringInfo.GetNextTextElement(Name);
}

public partial class ShellWindow : Window
{
    private static readonly (string Title, CredentialType? Type)[] Filters =
        [("All items", null), ("Passwords", CredentialType.Login), ("SSH keys", CredentialType.SshKey),
         ("Credit cards", CredentialType.Card), ("SSH hosts", CredentialType.Host)];
    private static readonly IBrush[] AccentColors = new[] { "#253249", "#2362C0", "#187469", "#7C438B", "#914E32" }
        .Select(x => (IBrush)new SolidColorBrush(Color.Parse(x))).ToArray();
    private const string Mask = "••••••••••••";
    private readonly string _directory;
    private readonly string _vaultPath;
    private readonly CredentialsCryptoService _vault;
    private EntryRow[] _allRows = [];
    private readonly DispatcherTimer _totpTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private TotpConfiguration? _totp;
    private bool _busy, _unlocked, _allowClose, _compact, _detailOpen, _editing, _refreshing;
    private Guid? _selectedId, _editId;
    private int _filter;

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
        DesktopFilters.ItemsSource = CompactFilters.ItemsSource = Filters.Select(f => f.Title).ToArray();
        DesktopFilters.SelectedIndex = CompactFilters.SelectedIndex = 0;
        DesktopFilters.SelectionChanged += (_, _) => ChangeFilter(DesktopFilters.SelectedIndex);
        CompactFilters.SelectionChanged += (_, _) => ChangeFilter(CompactFilters.SelectedIndex);
        Search.TextChanged += (_, _) => FilterRows();
        Entries.SelectionChanged += (_, _) => SelectRow();
        Add.Click += (_, _) => BeginEditor(createNew: true);
        Edit.Click += (_, _) => BeginEditor(createNew: false);
        Cancel.Click += (_, _) => FinishEditor();
        Back.Click += (_, _) => GoBack();
        Save.Click += async (_, _) => await SaveEntryAsync();
        UnlockButton.Click += async (_, _) => await UnlockAsync();
        LockDesktop.Click += async (_, _) => await LockAsync();
        LockCompact.Click += async (_, _) => await LockAsync();
        PropertyChanged += (_, change) =>
        {
            if (change.Property == ClientSizeProperty) ArrangePanes();
            if (change.Property == ActualTransparencyLevelProperty) UpdateBackdropFallback();
        };
        UpdateBackdropFallback();
        _totpTimer.Tick += (_, _) => RefreshTotp();
        Closed += (_, _) => _totpTimer.Stop();
        Opened += (_, _) => { ArrangePanes(); Master.Focus(); };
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

    // A solid app brush also follows theme changes when the platform does not repaint its fallback surface.
    private void UpdateBackdropFallback() =>
        Root.Classes.Set("fallback", ActualTransparencyLevel != WindowTransparencyLevel.Mica);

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
            LoadRows();
            ArrangePanes();
            Search.Focus();
            AnimateIn(ListPane);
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
            SetDetailStatus("Could not lock the vault.");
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
        _refreshing = false;
        Search.Text = Master.Text = ConfirmMaster.Text = "";
        ClearEditFields();
        Account.Text = Website.Text = Notes.Text = ItemName.Text = "";
        _selectedId = _editId = null;
        _editing = _detailOpen = false;
        Editor.IsVisible = Card.IsVisible = false;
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

    private void LoadRows()
    {
        _allRows = _vault.Credentials
            .Select(c => new EntryRow(c.Id, string.IsNullOrWhiteSpace(c.NameField.Value) ? "Untitled" : c.NameField.Value,
                string.Join("  ·  ", new[] { c.Login?.LoginField.Value, c.Login?.SiteField.Value }
                    .Where(s => !string.IsNullOrWhiteSpace(s))), c.Type, BadgeBrush(c.Type)))
            .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        FilterRows();
    }

    private void ChangeFilter(int index)
    {
        if (_refreshing || index < 0 || index == _filter) return;
        _filter = index;
        _refreshing = true;
        DesktopFilters.SelectedIndex = CompactFilters.SelectedIndex = index;
        _refreshing = false;
        FilterRows();
    }

    private void FilterRows()
    {
        if (!_unlocked || _refreshing) return;
        var (title, type) = Filters[_filter];
        var needle = Search.Text?.Trim() ?? "";
        var rows = _allRows.Where(x => (!type.HasValue || type == x.Type) &&
            (needle.Length == 0 || x.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                x.Subtitle.Contains(needle, StringComparison.OrdinalIgnoreCase))).ToArray();
        ListTitle.Text = title;
        Count.Text = $"{rows.Length:N0} {(rows.Length == 1 ? "item" : "items")}";
        var selected = rows.FirstOrDefault(x => x.Id == _selectedId) ?? (!_compact ? rows.FirstOrDefault() : null);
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
        if (_compact && _selectedId is not null) { _detailOpen = true; ArrangePanes(); }
        SetDetailStatus("");
        ShowCard();
        if (_compact) AnimateIn(Card);
    }

    private void ShowCard()
    {
        var c = Find(_selectedId);
        Card.IsVisible = c is not null && !_editing;
        Empty.IsVisible = c is null && !_editing;
        SetTotp(Card.IsVisible ? c?.Login?.Totp : null);
        if (c is null) return;
        ItemName.Text = string.IsNullOrWhiteSpace(c.NameField.Value) ? "Untitled" : c.NameField.Value;
        Initial.Text = System.Globalization.StringInfo.GetNextTextElement(ItemName.Text);
        Badge.Background = BadgeBrush(c.Type);
        ItemKind.Text = c.Type == CredentialType.Login ? "Password" : c.Type.ToString();
        Edit.IsVisible = LoginCard.IsVisible = c.Login is not null;
        Account.Text = OrBlank(c.Login?.LoginField.Value);
        Website.Text = OrBlank(c.Login?.SiteField.Value);
        MaskedPassword.Text = string.IsNullOrEmpty(c.Login?.PasswordField.Value) ? "Not set" : Mask;
        Notes.Text = c.OtherField.Value;
        NoteCard.IsVisible = !string.IsNullOrWhiteSpace(Notes.Text);
        Modified.Text = c.LastModifiedTime == default ? "" : $"Modified {c.LastModifiedTime.ToLocalTime():d MMM yyyy · HH:mm}";
    }

    private void SetTotp(TotpConfiguration? configuration)
    {
        _totp = configuration;
        _totpTimer.Stop();
        RefreshTotp();
        if (TotpCard.IsVisible) _totpTimer.Start();
    }

    private void RefreshTotp()
    {
        var code = "";
        var seconds = 0;
        var available = _totp is not null && TotpService.TryGetCode(_totp, DateTime.UtcNow, out code, out seconds);
        TotpCard.IsVisible = available;
        TotpCode.Text = available && code.Length == 6 ? code.Insert(3, " ") : code;
        TotpSeconds.Text = available ? $"{seconds}s" : "";
    }

    private void BeginEditor(bool createNew)
    {
        if (_busy || !_unlocked || _editing) return;
        var c = createNew ? null : Find(_selectedId);
        if (!createNew && c?.Login is null) return;
        _editing = true;
        _editId = c?.Id;
        _detailOpen = true;
        ListPane.IsEnabled = DesktopFilters.IsEnabled = false;
        EditorTitle.Text = createNew ? "New login" : "Edit login";
        NameInput.Text = c?.NameField.Value ?? "";
        AccountInput.Text = c?.Login.LoginField.Value ?? "";
        PasswordInput.Text = c?.Login.PasswordField.Value ?? "";
        WebsiteInput.Text = c?.Login.SiteField.Value ?? "";
        NotesInput.Text = c?.OtherField.Value ?? "";
        SetDetailStatus("");
        ShowCard();
        Editor.IsVisible = true;
        ArrangePanes();
        NameInput.Focus();
        AnimateIn(Editor, slide: true);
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
            if (_filter != 0 && Filters[_filter].Type != c.Type) ChangeFilter(0);
            Search.Text = "";
            LoadRows();
            FinishEditor();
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
        Editor.IsVisible = false;
        ListPane.IsEnabled = DesktopFilters.IsEnabled = true;
        SetDetailStatus("");
        if (_compact && _selectedId is null) _detailOpen = false;
        ShowCard();
        ArrangePanes();
        AnimateIn(Card);
    }

    private void ClearEditFields() => NameInput.Text = AccountInput.Text = PasswordInput.Text = WebsiteInput.Text = NotesInput.Text = "";

    private void GoBack()
    {
        if (_editing) FinishEditor();
        _refreshing = true;
        Entries.SelectedItem = null;
        _refreshing = false;
        _selectedId = null;
        _detailOpen = false;
        ArrangePanes();
        Search.Focus();
    }

    private void SetDetailStatus(string status)
    {
        DetailStatus.Text = status;
        DetailStatus.IsVisible = status.Length != 0;
    }

    private void ArrangePanes()
    {
        if (Workspace is null || ClientSize.Width <= 0) return;
        var compact = ClientSize.Width < 790;
        if (_compact != compact)
        {
            _compact = compact;
            if (!compact || !_editing)
            {
                _detailOpen = false;
                if (compact) GoBack();
                else if (_unlocked) FilterRows();
            }
        }
        Workspace.ColumnDefinitions[0].Width = new GridLength(compact ? 0 : 190);
        Workspace.ColumnDefinitions[1].Width = new GridLength(compact ? 0 : 315);
        Sidebar.IsVisible = !compact;
        CompactFilters.IsVisible = LockCompact.IsVisible = Back.IsVisible = compact;
        ListPane.IsVisible = !compact || !_detailOpen;
        DetailPane.IsVisible = !compact || _detailOpen;
        Grid.SetColumn(ListPane, compact ? 2 : 1);
    }

    private static void AnimateIn(Control control, bool slide = false)
    {
        if (!control.IsVisible)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (!control.IsVisible || ElementComposition.GetElementVisual(control) is not { } visual) return;
            var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
            fade.Duration = TimeSpan.FromMilliseconds(220);
            fade.InsertKeyFrame(0, 0.35f);
            fade.InsertKeyFrame(1, 1f);
            visual.StartAnimation("Opacity", fade);
            if (slide)
            {
                var destination = visual.Offset;
                var motion = visual.Compositor.CreateVector3DKeyFrameAnimation();
                motion.Duration = fade.Duration;
                motion.InsertKeyFrame(0, destination + new Vector3D(0, 12, 0));
                motion.InsertKeyFrame(1, destination, new Avalonia.Animation.Easings.CubicEaseOut());
                visual.StartAnimation("Offset", motion);
            }
        }, DispatcherPriority.Render);
    }

    private static string OrBlank(string? value) => string.IsNullOrWhiteSpace(value) ? "Not set" : value;
    private static IBrush BadgeBrush(CredentialType type) => AccentColors[(int)((uint)type % (uint)AccentColors.Length)];
}
