using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Erapkey.Core.Localization;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Erapkey.WinUI.Helpers;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Erapkey.WinUI.ViewModels;

public enum SortType { Name, Created, Modified }

/// <summary>Entries under one list header: an initial when sorted by name, otherwise a month.</summary>
public sealed class EntryGroup(string header, IEnumerable<EntryViewModel> items) : List<EntryViewModel>(items)
{
    public string Header { get; } = header;
}

public sealed record GroupOption(Guid? Id, string Name, string Icon)
{
    public static GroupOption None { get; } = new(null, L.Get("NoPasswordGroup"), "\uE8B7");
    public override string ToString() => Name;
}

/// <summary>The entries list and the details card, as in the WPF PasswordsControl.</summary>
public sealed partial class PasswordsViewModel(MainViewModel main) : ObservableObject
{
    public ObservableCollection<EntryViewModel> Entries { get; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<EntryGroup> Groups { get; private set; } = new List<EntryGroup>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial int DisplayedCount { get; private set; }

    public bool IsEmpty => DisplayedCount == 0;

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortByName), nameof(SortByCreated), nameof(SortByModified), nameof(DescendingText), nameof(AscendingText))]
    public partial SortType Sort { get; set; } = SortType.Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAscending))]
    public partial bool IsDescending { get; set; }

    public bool SortByName => Sort == SortType.Name;
    public bool SortByCreated => Sort == SortType.Created;
    public bool SortByModified => Sort == SortType.Modified;
    public bool IsAscending => !IsDescending;
    public string DescendingText => L.Get(SortByName ? "Descending" : "NewestFirst");
    public string AscendingText => L.Get(SortByName ? "Ascending" : "OldestFirst");

    public NavItem? Filter { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderEntry), nameof(HasDetails), nameof(CanEdit), nameof(CurrentGroup))]
    public partial EntryViewModel? Selected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderEntry), nameof(HasDetails), nameof(CanEdit))]
    public partial bool IsEditing { get; private set; }

    [ObservableProperty]
    public partial bool IsAdding { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderEntry), nameof(HasDetails))]
    public partial EntryViewModel? Draft { get; private set; }

    [ObservableProperty]
    public partial GroupOption? DraftGroup { get; set; }

    /// <summary>The entry the card shows: the draft while editing, otherwise the selected one.</summary>
    public EntryViewModel? HeaderEntry => IsEditing ? Draft : Selected;
    public bool HasDetails => HeaderEntry is not null;
    public bool CanEdit => Selected is not null && !IsEditing;

    [ObservableProperty]
    public partial IReadOnlyList<GroupOption> GroupOptions { get; private set; } = new[] { GroupOption.None };

    public GroupOption CurrentGroup => Option(Selected?.GroupId);

    private IReadOnlyList<SshKeyOption> SshKeyOptions =>
        Entries.Where(e => e.Data is SshKeyEntry)
            .Select(e => new SshKeyOption(e.Id, e.Name, ((SshKeyEntry)e.Data).KeyType))
            .Prepend(SshKeyOption.None).ToList();

    partial void OnSearchTextChanged(string value) => Refresh();
    partial void OnSortChanged(SortType value) => Refresh();
    partial void OnIsDescendingChanged(bool value) => Refresh();

    partial void OnSelectedChanged(EntryViewModel? oldValue, EntryViewModel? newValue)
    {
        oldValue?.Data.HideSecrets();
        if (newValue is not null && IsEditing)
            CancelEdit();
        EditCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsEditingChanged(bool value)
    {
        EditCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    public void SetFilter(NavItem filter)
    {
        if (Filter == filter)
            return;
        Filter = filter;
        if (IsEditing)
            CancelEdit();
        Refresh();
        if (Selected is not null && !Groups.Any(g => g.Contains(Selected)))
            Selected = null;
    }

    /// <summary>Called by the page once a second: TOTP codes of the shown entry.</summary>
    public void Tick()
    {
        if (HeaderEntry?.Data is LoginEntry login)
            login.UpdateTotp(DateTime.UtcNow);
    }

    public void Refresh()
    {
        var culture = LocalizationManager.Instance.Culture;
        var search = SearchText?.Trim() ?? "";
        var shown = Entries.Where(e => Filter switch
        {
            { Kind: NavKind.Category } f => e.Type == f.Category,
            { Kind: NavKind.Group, Group: { } g } => e.GroupId == g.Id,
            _ => true
        }).Where(e => search.Length == 0
            || e.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || e.Data.Subtitle.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || e.Data is LoginEntry { Website: var site } && site.Contains(search, StringComparison.CurrentCultureIgnoreCase));

        IEnumerable<EntryViewModel> sorted = Sort switch
        {
            SortType.Created => shown.OrderBy(e => e.CreationTime),
            SortType.Modified => shown.OrderBy(e => e.LastModifiedTime),
            _ => shown.OrderBy(e => e.Name, StringComparer.Create(culture, ignoreCase: true))
        };
        if (IsDescending)
            sorted = sorted.Reverse();

        var list = sorted.ToList();
        Groups = list.GroupBy(e => GroupKey(e, culture))
            .Select(g => new EntryGroup(g.Key, g))
            .ToList();
        DisplayedCount = list.Count;
    }

    private string GroupKey(EntryViewModel entry, CultureInfo culture)
    {
        if (Sort == SortType.Name)
        {
            var name = entry.Name.TrimStart();
            return name.Length > 0 && char.IsLetter(name, 0)
                ? StringInfo.GetNextTextElement(name).ToUpper(culture)
                : "#";
        }

        var date = Sort == SortType.Created ? entry.CreationTime : entry.LastModifiedTime;
        return date == default ? L.Get("NoDate") : date.ToLocalTime().ToString("Y", culture);
    }

    [RelayCommand]
    private void SortBy(string sort) => Sort = Enum.Parse<SortType>(sort);

    [RelayCommand]
    private void OrderBy(string order) => IsDescending = order == "Descending";

    [RelayCommand]
    private void NewItem(string type)
    {
        var kind = Enum.Parse<CredentialType>(type);
        EntryData data = kind switch
        {
            CredentialType.SshKey => new SshKeyEntry(),
            CredentialType.Card => new CardEntry(),
            CredentialType.Host => new HostEntry { SshKeyOptions = SshKeyOptions, SshKey = SshKeyOption.None },
            _ => new LoginEntry()
        };
        Selected = null;
        // A new entry starts in the group being shown, as in the WPF client.
        var group = Filter is { Kind: NavKind.Group, Group: { } g } ? g.Id : (Guid?)null;
        StartEditing(new EntryViewModel(data) { GroupId = group }, adding: true);
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Edit()
    {
        if (Selected is { } entry)
        {
            var draft = entry.Clone();
            if (draft.Data is HostEntry host)
            {
                host.SshKeyOptions = SshKeyOptions;
                host.SshKey = host.SshKeyOptions.FirstOrDefault(o => o.Id == host.SshKey?.Id) ?? SshKeyOption.None;
            }
            StartEditing(draft, adding: false);
        }
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task DeleteAsync()
    {
        if (Selected is not { } entry)
            return;
        var confirmed = await main.Dialogs.ConfirmAsync(L.Get("DeleteItem"),
            L.Format("MoveToTrashHint", MainViewModel.TrashRetentionDays), L.Get("Delete"));
        if (!confirmed)
            return;
        Selected = null;
        Entries.Remove(entry);
        main.Trash.Add(entry);
        Refresh();
        main.Dialogs.ShowStatus(L.Format("MovedToTrash", entry.Name));
    }

    /// <summary>Context menu of a list item.</summary>
    public void EditEntry(EntryViewModel entry)
    {
        Selected = entry;
        Edit();
    }

    public async Task DeleteEntryAsync(EntryViewModel entry)
    {
        Selected = entry;
        await DeleteAsync();
    }

    [RelayCommand]
    private void SaveEdit()
    {
        if (Draft is not { } draft)
            return;
        draft.GroupId = DraftGroup?.Id;
        if (draft.Data is LoginEntry login)
        {
            if (login.RemoveTotp)
                login.Totp = null;
            if (TotpService.TryParse(login.TotpSetup, out var totp))
                login.Totp = totp;
            login.RemoveTotp = false;
            login.TotpSetup = "";
        }

        EntryViewModel saved;
        if (IsAdding)
        {
            draft.CreationTime = draft.LastModifiedTime = DateTime.UtcNow;
            Entries.Add(draft);
            saved = draft;
        }
        else
        {
            saved = Selected!;
            saved.Apply(draft);
        }

        IsEditing = IsAdding = false;
        Draft = null;
        Refresh();
        Selected = Groups.Any(g => g.Contains(saved)) ? saved : null;
        OnPropertyChanged(nameof(CurrentGroup));
    }

    [RelayCommand]
    private void CancelEdit()
    {
        IsEditing = IsAdding = false;
        Draft = null;
    }

    public void RefreshGroups()
    {
        GroupOptions = main.Groups.Select(g => new GroupOption(g.Id, g.Name, g.Icon)).Prepend(GroupOption.None).ToList();
        OnPropertyChanged(nameof(CurrentGroup));
    }

    private void StartEditing(EntryViewModel draft, bool adding)
    {
        IsAdding = adding;
        Draft = draft;
        RefreshGroups();
        DraftGroup = GroupOptions.FirstOrDefault(o => o.Id == draft.GroupId) ?? GroupOption.None;
        IsEditing = true;
        Tick();
    }

    private GroupOption Option(Guid? id) =>
        id is { } value && main.Groups.FirstOrDefault(g => g.Id == value) is { } group
            ? new GroupOption(group.Id, group.Name, group.Icon)
            : GroupOption.None;
}
