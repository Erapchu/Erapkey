using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Erapkey.Core.Localization;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Erapkey.Core.Settings;
using Erapkey.Windows.Ssh;
using Erapkey.WinUI.Helpers;
using Microsoft.Extensions.Logging;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace Erapkey.WinUI.ViewModels;

/// <summary>Entries under one list header: an initial when sorted by name, otherwise a month.</summary>
public sealed class EntryGroup(string header, IEnumerable<EntryViewModel> items) : ObservableCollection<EntryViewModel>(items)
{
    public string Header { get; } = header;
}

public sealed record GroupOption(Guid? Id, string Name, string Icon)
{
    public static GroupOption None => new(null, L.Get("NoPasswordGroup"), "");

    public override string ToString() => Name;
}

/// <summary>
/// The entries list and the details card, ported from the WPF PasswordsViewModel: search, sort, the category or group
/// shown, selection, the inline editor and saving into the vault.
/// </summary>
public sealed partial class PasswordsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly CredentialsCryptoService _vault;
    private readonly AppSettingsService _settings;
    private readonly SshAgentServer _sshAgent;
    private readonly ILogger _logger;
    private readonly List<EntryViewModel> _entries = [];
    private Task? _initialLoad;
    private int _displayRequest;
    private Guid? _originalGroupId;
    private bool _passwordVisible;

    public PasswordsViewModel(MainViewModel main, CredentialsCryptoService vault, AppSettingsService settings,
        SshAgentServer sshAgent, ILogger logger)
    {
        _main = main;
        _vault = vault;
        _settings = settings;
        _sshAgent = sshAgent;
        _logger = logger;
        Sort = settings.Sort is SortType.Created or SortType.Modified ? settings.Sort : SortType.Name;
        IsDescending = settings.Order == OrderType.Descending;
        DetailsPaneRatio = settings.DetailsPaneRatio is > 0 and < 1 ? settings.DetailsPaneRatio : 0.5;
        RefreshGroupOptions();
    }

    /// <summary>
    /// The entries shown, under their headers. Adding, editing, deleting and searching change it in place, so the list
    /// animates the rows that come and go; loading, another category or another sort replace it.
    /// </summary>
    [ObservableProperty]
    public partial ObservableCollection<EntryGroup> Groups { get; private set; } = [];

    /// <summary>The entries shown, in order: Up and Down in the search box move through them.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<EntryViewModel> Displayed { get; private set; } = [];

    /// <summary>
    /// Set while <see cref="Groups"/> changes in place: the list drops the selection of a row it removes or moves,
    /// and the view model selects again afterwards.
    /// </summary>
    public bool IsUpdatingList { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial int DisplayedCount { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasLoaded { get; private set; }

    public bool IsEmpty => HasLoaded && DisplayedCount == 0;

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    partial void OnSearchTextChanged(string value) => _ = DisplayAsync(keepSelection: true);

    #region Sort

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortByName), nameof(SortByCreated), nameof(SortByModified), nameof(DescendingText), nameof(AscendingText))]
    public partial SortType Sort { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAscending))]
    public partial bool IsDescending { get; private set; }

    public bool SortByName => Sort == SortType.Name;
    public bool SortByCreated => Sort == SortType.Created;
    public bool SortByModified => Sort == SortType.Modified;
    public bool IsAscending => !IsDescending;
    public string DescendingText => L.Get(SortByName ? "Descending" : "NewestFirst");
    public string AscendingText => L.Get(SortByName ? "Ascending" : "OldestFirst");

    [RelayCommand]
    private async Task SortByAsync(string sort)
    {
        var value = Enum.Parse<SortType>(sort);
        if (Sort == value)
            return;
        Sort = value;
        _settings.Sort = value;
        await SaveSettingsAsync();
        await DisplayAsync(keepSelection: true, rebuild: true);
    }

    [RelayCommand]
    private async Task OrderByAsync(string order)
    {
        var descending = order == nameof(OrderType.Descending);
        if (IsDescending == descending)
            return;
        IsDescending = descending;
        _settings.Order = descending ? OrderType.Descending : OrderType.Ascending;
        await SaveSettingsAsync();
        await DisplayAsync(keepSelection: true, rebuild: true);
    }

    /// <summary>The share of the width the details card takes; kept in the settings.</summary>
    public double DetailsPaneRatio { get; private set; }

    public async Task SaveDetailsPaneRatioAsync(double ratio)
    {
        if (ratio is <= 0 or >= 1 || Math.Abs(ratio - DetailsPaneRatio) < 0.001)
            return;
        DetailsPaneRatio = ratio;
        _settings.DetailsPaneRatio = ratio;
        await SaveSettingsAsync();
    }

    private async Task SaveSettingsAsync()
    {
        try
        {
            await _settings.Save();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save the settings.");
        }
    }

    #endregion

    #region Filter

    /// <summary>The sidebar item shown: all entries, a category or a group.</summary>
    public NavItem? Filter { get; private set; }

    private Guid? FilterGroupId => Filter is { Kind: NavKind.Group, Group: { } group } ? group.Id : null;

    /// <summary>The entry type shown, when the sidebar shows a category: "new item" creates that type directly.</summary>
    public CredentialType? FilterCategory => Filter is { Kind: NavKind.Category } item ? item.Category : null;

    public bool HasCategoryFilter => FilterCategory.HasValue;

    public void SetFilter(NavItem filter)
    {
        if (Filter == filter)
            return;
        Filter = filter;
        OnPropertyChanged(nameof(FilterCategory));
        OnPropertyChanged(nameof(HasCategoryFilter));
        if (IsEditing && !IsSavingEdit)
            CancelEdit();
        _ = DisplayAsync(keepSelection: true, rebuild: true);
    }

    #endregion

    #region Loading and display

    public Task LoadAsync() => _initialLoad ??= LoadCoreAsync();

    private async Task LoadCoreAsync()
    {
        try
        {
            var credentials = _vault.Credentials;
            var assignments = _vault.GroupAssignments;
            var entries = await Task.Run(() => credentials
                .Select(c => new EntryViewModel(c, assignments.TryGetValue(c.Id, out var group) ? group : null, this))
                .ToList());
            _entries.AddRange(entries);
            await DisplayAsync(rebuild: true);
            HasLoaded = true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, string.Empty);
        }
    }

    /// <summary>Reads the entries again: after a restore from the trash, a sync or a backup.</summary>
    public async Task ReloadAsync()
    {
        try
        {
            if (_initialLoad is not null)
                await _initialLoad;
            if (IsEditing && !IsSavingEdit)
                CancelEdit();
            var assignments = _vault.GroupAssignments;
            _entries.Clear();
            _entries.AddRange(_vault.Credentials.Select(c => new EntryViewModel(c, assignments.TryGetValue(c.Id, out var group) ? group : null, this)));
            RefreshGroupOptions();
            await DisplayAsync(keepSelection: true, rebuild: true);
            HasLoaded = true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, string.Empty);
        }
    }

    /// <summary>
    /// Filters and sorts off the UI thread; a newer request drops the result of an older one. With
    /// <paramref name="rebuild"/> the list gets new groups, otherwise only the rows that changed come and go.
    /// </summary>
    private async Task DisplayAsync(bool keepSelection = false, EntryViewModel? preferredSelection = null, bool rebuild = false)
    {
        var request = ++_displayRequest;
        try
        {
            var search = SearchText;
            var sort = Sort;
            var order = IsDescending ? OrderType.Descending : OrderType.Ascending;
            var entries = _entries.ToList();
            var groupId = FilterGroupId;
            var category = FilterCategory;
            var culture = LocalizationManager.Instance.Culture;
            var noDate = L.Get("NoDate");
            var (list, groups) = await Task.Run(() =>
            {
                if (groupId.HasValue)
                    entries.RemoveAll(e => e.GroupId != groupId);
                if (category.HasValue)
                    entries.RemoveAll(e => e.Type != category);
                if (!string.IsNullOrEmpty(search))
                {
                    var matcher = new CredentialSearch(search);
                    entries.RemoveAll(e => !matcher.MatchesAny(e.SearchableTexts));
                }

                var sorted = EntryOrdering.Sort(entries, sort, order, e => e.Name, e => e.CreationTime.ToLocalTime(), e => e.LastModifiedTime.ToLocalTime());
                var grouped = sorted
                    .GroupBy(e => EntryOrdering.GetGroupKey(sort, e.Name, e.CreationTime.ToLocalTime(), e.LastModifiedTime.ToLocalTime()))
                    .Select(g => new EntryGroup(g.Key switch
                    {
                        DateTime month => month.ToString("Y", culture),
                        string initial => initial,
                        _ => noDate
                    }, g))
                    .ToList();
                return (sorted, grouped);
            });
            if (request != _displayRequest)
                return;

            RefreshSshKeyOptions();
            var selection = preferredSelection ?? (keepSelection ? Selected : null);
            if (rebuild)
                Groups = new ObservableCollection<EntryGroup>(groups);
            else
                UpdateGroups(groups);
            DisplayedCount = list.Count;
            if (!IsEditing)
                Selected = (selection is null ? null : list.Find(e => e.Id == selection.Id)) ?? list.FirstOrDefault();
            // Last: the list selects the row of Selected again when Displayed changes.
            Displayed = list;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, string.Empty);
        }
    }

    /// <summary>Brings <see cref="Groups"/> to <paramref name="target"/> with as few removals and insertions as it takes.</summary>
    private void UpdateGroups(IReadOnlyList<EntryGroup> target)
    {
        IsUpdatingList = true;
        try
        {
            var headers = target.Select(group => group.Header).ToHashSet();
            for (var index = Groups.Count - 1; index >= 0; index--)
            {
                if (!headers.Contains(Groups[index].Header))
                    Groups.RemoveAt(index);
            }

            for (var index = 0; index < target.Count; index++)
            {
                var wanted = target[index];
                var found = -1;
                for (var other = index; other < Groups.Count; other++)
                {
                    if (Groups[other].Header == wanted.Header)
                    {
                        found = other;
                        break;
                    }
                }

                if (found < 0)
                {
                    // A new header comes with its rows.
                    Groups.Insert(index, wanted);
                    continue;
                }
                if (found != index)
                {
                    var group = Groups[found];
                    Groups.RemoveAt(found);
                    Groups.Insert(index, group);
                }
                UpdateEntries(Groups[index], wanted);
            }
        }
        finally
        {
            IsUpdatingList = false;
        }
    }

    /// <summary>Rows are matched by entry id: a saved edit is a new view model of the same entry and takes its row.</summary>
    private static void UpdateEntries(EntryGroup current, EntryGroup target)
    {
        var ids = target.Select(entry => entry.Id).ToHashSet();
        for (var index = current.Count - 1; index >= 0; index--)
        {
            if (!ids.Contains(current[index].Id))
                current.RemoveAt(index);
        }

        for (var index = 0; index < target.Count; index++)
        {
            var wanted = target[index];
            var found = -1;
            for (var other = index; other < current.Count; other++)
            {
                if (current[other].Id == wanted.Id)
                {
                    found = other;
                    break;
                }
            }

            if (found < 0)
            {
                current.Insert(index, wanted);
            }
            else if (found != index)
            {
                current.RemoveAt(found);
                current.Insert(index, wanted);
            }
            else if (!ReferenceEquals(current[index], wanted))
            {
                current[index] = wanted;
            }
        }
    }

    /// <summary>Up and Down in the search box.</summary>
    public bool MoveSelection(int delta)
    {
        if (IsEditing || Displayed.Count == 0)
            return false;
        var index = Selected is null ? -1 : IndexOf(Selected);
        var next = Math.Clamp(index + delta, 0, Displayed.Count - 1);
        if (index == next)
            return false;
        Selected = Displayed[next];
        return true;
    }

    private int IndexOf(EntryViewModel entry)
    {
        for (var index = 0; index < Displayed.Count; index++)
        {
            if (ReferenceEquals(Displayed[index], entry))
                return index;
        }
        return -1;
    }

    /// <summary>Called by the page once a second: the TOTP code of the shown entry.</summary>
    public void Tick()
    {
        if (HeaderEntry?.Data is LoginEntry login)
            login.UpdateTotp(DateTime.UtcNow);
    }

    #endregion

    #region Selection and editing

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderEntry), nameof(HasDetails), nameof(CurrentGroup), nameof(CanDelete))]
    [NotifyCanExecuteChangedFor(nameof(EditCommand))]
    public partial EntryViewModel? Selected { get; set; }

    partial void OnSelectedChanged(EntryViewModel? oldValue, EntryViewModel? newValue)
    {
        // The password stays revealed from one login to the next, as in the WPF client; other secrets hide again.
        if (oldValue?.Data is LoginEntry oldLogin)
            _passwordVisible = oldLogin.IsPasswordRevealed;
        oldValue?.Data.HideSecrets();
        if (newValue?.Data is LoginEntry newLogin)
            newLogin.IsPasswordRevealed = _passwordVisible;
        if (newValue is not null && IsEditing && !IsSavingEdit)
            CancelEdit();
        Tick();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderEntry), nameof(IsEditing), nameof(IsAdding), nameof(CanDelete))]
    [NotifyCanExecuteChangedFor(nameof(EditCommand), nameof(SaveEditCommand), nameof(CancelEditCommand))]
    public partial EntryViewModel? Draft { get; private set; }

    partial void OnDraftChanged(EntryViewModel? oldValue, EntryViewModel? newValue)
    {
        if (oldValue is not null)
            oldValue.PropertyChanged -= Draft_PropertyChanged;
        if (newValue is not null)
            newValue.PropertyChanged += Draft_PropertyChanged;
    }

    private void Draft_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EntryViewModel.HasName))
            SaveEditCommand.NotifyCanExecuteChanged();
    }

    private bool _isNewDraft;

    public bool IsEditing => Draft is not null;

    public bool IsAdding => IsEditing && _isNewDraft;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    [NotifyCanExecuteChangedFor(nameof(EditCommand), nameof(SaveEditCommand), nameof(CancelEditCommand), nameof(NewItemCommand))]
    public partial bool IsSavingEdit { get; private set; }

    /// <summary>The entry whose TOTP code ticks: the draft while editing, otherwise the selected one.</summary>
    public EntryViewModel? HeaderEntry => Draft ?? Selected;

    /// <summary>Whether the details card shows an entry; drafts are edited in a dialog.</summary>
    public bool HasDetails => Selected is not null;

    public bool CanEdit => Selected is not null && !IsEditing && !IsSavingEdit;

    public bool CanDelete => CanEdit;

    [ObservableProperty]
    public partial IReadOnlyList<GroupOption> GroupOptions { get; private set; } = new[] { GroupOption.None };

    [ObservableProperty]
    public partial GroupOption? DraftGroup { get; set; }

    public GroupOption CurrentGroup => Option(Selected is { } entry ? _vault.GetGroupId(entry.Id) : null);

    public void RefreshGroupOptions()
    {
        var draftGroupId = DraftGroup?.Id;
        GroupOptions = _vault.PasswordGroups.Select(g => new GroupOption(g.Id, g.Name, g.Icon)).Prepend(GroupOption.None).ToList();
        DraftGroup = Option(draftGroupId is { } id && GroupOptions.Any(o => o.Id == id) ? id : _originalGroupId);
        OnPropertyChanged(nameof(CurrentGroup));
    }

    private GroupOption Option(Guid? id) => GroupOptions.FirstOrDefault(o => o.Id == id && id.HasValue) ?? GroupOptions[0];

    private bool CanAdd() => !IsSavingEdit;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task NewItemAsync(string type)
    {
        if (_initialLoad is not null)
            await _initialLoad;
        if (!CanAdd())
            return;

        var draft = new EntryViewModel(Credential.CreateNew(Enum.Parse<CredentialType>(type)), FilterGroupId, this);
        if (draft.Data is HostEntry host)
            host.SshKeyOptions = SshKeyOptions;
        // A new entry starts in the group being shown, as in the WPF client.
        StartDraft(draft, FilterGroupId, isNew: true);
        await _main.Dialogs.EditEntryAsync(this);
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task EditAsync()
    {
        if (Selected is not { } entry)
            return;
        var draft = entry.Clone();
        if (draft.Data is HostEntry host)
            host.SshKeyOptions = SshKeyOptions;
        StartDraft(draft, _vault.GetGroupId(entry.Id), isNew: false);
        await _main.Dialogs.EditEntryAsync(this);
    }

    private void StartDraft(EntryViewModel draft, Guid? groupId, bool isNew)
    {
        _isNewDraft = isNew;
        _originalGroupId = isNew ? null : groupId;
        DraftGroup = Option(groupId);
        if (draft.Data is LoginEntry login)
            login.EstimatesStrength = true;
        Draft = draft;
        Tick();
    }

    private bool CanFinishEdit() => IsEditing && !IsSavingEdit;

    // Saving needs a name; the Save button stays disabled until one is entered.
    private bool CanSaveEdit() => CanFinishEdit() && Draft!.HasName;

    [RelayCommand(CanExecute = nameof(CanFinishEdit))]
    private void CancelEdit() => Draft = null;

    [RelayCommand(CanExecute = nameof(CanSaveEdit))]
    private async Task SaveEditAsync()
    {
        if (Draft is not { } draft)
            return;

        var login = draft.Data as LoginEntry;
        var originalTotp = login?.Model.Totp;
        TotpConfiguration? totp = null;
        if (login != null && !login.TryGetEditedTotp(out totp))
        {
            login.HasInvalidTotp = true;
            return;
        }

        var groupId = DraftGroup?.Id;
        var changeGroup = groupId != _originalGroupId;
        var isNew = IsAdding;
        IsSavingEdit = true;
        try
        {
            draft.Model.LastModifiedTime = DateTime.UtcNow;
            if (isNew)
                draft.Model.CreationTime = draft.Model.LastModifiedTime;
            if (login != null)
                login.Model.Totp = totp;

            EntryViewModel saved = draft;
            if (!await SaveAsync(async () =>
                {
                    if (isNew)
                        await _vault.AddCredential(draft.Model, groupId);
                    else
                        saved = new EntryViewModel(await _vault.EditCredential(draft.Model, groupId, changeGroup), groupId, this);
                }))
            {
                if (login != null)
                    login.Model.Totp = originalTotp;
                return;
            }

            saved.GroupId = groupId;
            var index = _entries.FindIndex(e => e.Id == draft.Id);
            if (index >= 0)
                _entries[index] = saved;
            else if (isNew)
                _entries.Add(saved);

            var stillEditing = ReferenceEquals(Draft, draft);
            if (stillEditing)
                Draft = null;
            await DisplayAsync(keepSelection: true, preferredSelection: stillEditing ? saved : null);
        }
        finally
        {
            IsSavingEdit = false;
        }
    }

    /// <summary>What happens to a deleted entry, shown when deletion is confirmed.</summary>
    public static string MoveToTrashHint => L.Format("MoveToTrashHint", MainViewModel.TrashRetentionDays);

    /// <summary>Moves the entry to the trash ("Deleted"); the entry at the same place in the list is selected next.</summary>
    private async Task MoveToTrashAsync(EntryViewModel entry)
    {
        if (!await SaveAsync(() => _vault.MoveToTrash(entry.Model)))
            return;
        _main.Dialogs.ShowStatus(L.Format("MovedToTrash", entry.Name));
        var index = Math.Min(IndexOf(entry), Displayed.Count - 2);
        _entries.Remove(entry);
        if (ReferenceEquals(Selected, entry))
            Selected = null;
        await DisplayAsync();
        if (index >= 0 && index < Displayed.Count)
            Selected = Displayed[index];
    }

    /// <summary>Context menu of a list item.</summary>
    public void EditEntry(EntryViewModel entry)
    {
        Selected = entry;
        if (EditCommand.CanExecute(null))
            EditCommand.Execute(null);
    }

    /// <summary>Moves an entry to Deleted once the view has asked (<see cref="Views.DeleteConfirmation"/>).</summary>
    public async Task DeleteEntryAsync(EntryViewModel entry)
    {
        if (CanDelete)
            await MoveToTrashAsync(entry);
    }

    /// <summary>Selects an entry asked for by the browser extension, in the list of all entries.</summary>
    public async Task SelectEntryAsync(Guid id)
    {
        if (_initialLoad is not null)
            await _initialLoad;
        if (IsEditing || _entries.Find(e => e.Id == id) is not { } entry)
            return;
        SearchText = "";
        await DisplayAsync(preferredSelection: entry);
    }

    private async Task<bool> SaveAsync(Func<Task> save)
    {
        try
        {
            await save();
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save the password vault.");
            _main.Dialogs.ShowStatus(L.Get("SavePasswordVaultFailed"));
            return false;
        }
    }

    #endregion

    #region Groups

    public bool IsSavingGroups { get; private set; }

    public Task<bool> SaveGroupAsync(PasswordGroup group, bool isNew) =>
        SaveGroupsAsync(() => _vault.SaveGroup(group, isNew));

    public async Task<bool> DeleteGroupAsync(PasswordGroup group)
    {
        if (!await SaveGroupsAsync(() => _vault.DeleteGroup(group.Id)))
            return false;
        foreach (var entry in _entries.Where(e => e.GroupId == group.Id))
            entry.GroupId = null;
        return true;
    }

    public bool CanMoveToGroup(IReadOnlyCollection<Guid> ids, Guid? groupId) =>
        !IsSavingGroups &&
        (groupId == null || _vault.PasswordGroups.Any(g => g.Id == groupId)) &&
        ids.Any(id => _vault.GetGroupId(id) != groupId);

    /// <summary>Drag and drop onto a group, or onto "All" to take entries out of their group.</summary>
    public async Task MoveToGroupAsync(IReadOnlyCollection<Guid> ids, Guid? groupId)
    {
        if (!CanMoveToGroup(ids, groupId))
            return;
        if (!await SaveGroupsAsync(() => _vault.MoveCredentials(ids, groupId)))
            return;
        foreach (var entry in _entries.Where(e => ids.Contains(e.Id)))
            entry.GroupId = groupId;
        OnPropertyChanged(nameof(CurrentGroup));
        if (FilterGroupId.HasValue)
            await DisplayAsync(keepSelection: true);
    }

    private async Task<bool> SaveGroupsAsync(Func<Task> save)
    {
        if (IsSavingGroups)
            return false;
        IsSavingGroups = true;
        try
        {
            await save();
            RefreshGroupOptions();
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save password groups.");
            _main.Dialogs.ShowStatus(L.Get("SavePasswordGroupsFailed"));
            return false;
        }
        finally
        {
            IsSavingGroups = false;
        }
    }

    #endregion

    #region Hosts

    /// <summary>The SSH key entries, for the key picker of the host editor and the host view.</summary>
    public IReadOnlyList<SshKeyOption> SshKeyOptions { get; private set; } = [];

    private void RefreshSshKeyOptions()
    {
        var options = _entries
            .Where(e => e.Data is SshKeyEntry)
            .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(e => new SshKeyOption(e.Id, e.Name, ((SshKeyEntry)e.Data).KeyType))
            .Prepend(SshKeyOption.None)
            .ToList();
        if (options.SequenceEqual(SshKeyOptions))
            return;
        SshKeyOptions = options;
        foreach (var entry in _entries)
        {
            if (entry.Data is HostEntry host)
                host.SshKeyOptions = options;
        }
    }

    public void CopySshCommand(HostEntry host)
    {
        if (host.HasHostname)
            _main.Dialogs.Copy(SshCommands.BuildCommandLine(GetSshArguments(host)));
    }

    /// <summary>Opens the connection in Windows Terminal or a console window.</summary>
    public void ConnectSsh(HostEntry host)
    {
        if (!host.HasHostname)
            return;
        var title = host.Entry.Name;
        try
        {
            SshCommands.Connect(string.IsNullOrWhiteSpace(title) ? host.Destination : title, GetSshArguments(host));
        }
        catch (FileNotFoundException)
        {
            _main.Dialogs.ShowStatus(L.Get("SshClientMissing"));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _logger.LogError(ex, "Failed to start the SSH connection");
            _main.Dialogs.ShowStatus(L.Format("ConnectSshFailed", ex.Message));
        }
    }

    /// <summary>ssh arguments for the host; with a linked key and a running agent, sign-in goes through the agent.</summary>
    private IReadOnlyList<string> GetSshArguments(HostEntry host)
    {
        string? identityFile = null;
        if (_sshAgent.IsRunning && host.SshKeyId is { } keyId &&
            _entries.Find(e => e.Id == keyId)?.Data is SshKeyEntry { HasPublicKey: true } key)
        {
            try
            {
                identityFile = SshCommands.WritePublicKey(keyId, key.PublicKey);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Failed to write the public key file");
            }
        }
        return SshCommands.BuildArguments(host.Port, host.Destination, identityFile, identityFile == null ? null : _sshAgent.IdentityAgentPath);
    }

    #endregion
}
