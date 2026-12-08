using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Erapkey.Core.Models;
using Erapkey.WinUI.Helpers;
using System.Collections.ObjectModel;

namespace Erapkey.WinUI.ViewModels;

/// <summary>The window: the sidebar, the page header and the pages' view models.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    public static int TrashRetentionDays => (int)PasswordVault.TrashRetention.TotalDays;

    public MainViewModel()
    {
        Passwords = new PasswordsViewModel(this);
        Trash = new TrashViewModel(this);

        AllPasswords = new NavItem(NavKind.All, "AllPasswords", "\uE72E");
        TrashItem = new NavItem(NavKind.Trash, "Trash", "\uE74D");
        SettingsItem = new NavItem(NavKind.Settings, "Settings", "\uE713");
        AddGroupAction = new NavAction(L.Get("AddPasswordGroup"), "\uE710", AddGroupCommand);

        MenuItems.Add(AllPasswords);
        MenuItems.Add(new NavHeader(L.Get("Categories")));
        MenuItems.Add(new NavItem(NavKind.Category, "CategoryLogins", "\uE8D7", CredentialType.Login));
        MenuItems.Add(new NavItem(NavKind.Category, "CategorySshKeys", "\uE756", CredentialType.SshKey));
        MenuItems.Add(new NavItem(NavKind.Category, "CategoryCards", "\uE8C7", CredentialType.Card));
        MenuItems.Add(new NavItem(NavKind.Category, "CategoryHosts", "\uE977", CredentialType.Host));
        MenuItems.Add(new NavHeader(L.Get("PasswordGroups")));
        FooterItems.Add(TrashItem);
        FooterItems.Add(SettingsItem);

        DemoData.Fill(this);
        foreach (var group in Groups)
            MenuItems.Add(new NavItem(group, EditGroupCommand, DeleteGroupCommand));
        MenuItems.Add(AddGroupAction);
        Passwords.RefreshGroups();
        Passwords.Refresh();

        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.IsUpdateReady))
                SettingsItem.HasBadge = Settings.IsUpdateReady;
        };
        SelectedNav = AllPasswords;
    }

    /// <summary>Set by the window before anything can ask for a dialog.</summary>
    public IDialogService Dialogs { get; set; } = null!;

    public PasswordsViewModel Passwords { get; }
    public TrashViewModel Trash { get; }
    public SettingsViewModel Settings { get; } = new();

    public List<PasswordGroup> Groups { get; } = [];

    public NavItem AllPasswords { get; }
    public NavItem TrashItem { get; }
    public NavItem SettingsItem { get; }
    private NavAction AddGroupAction { get; }

    /// <summary>All entries, categories and groups; scrolls in the sidebar.</summary>
    public ObservableCollection<object> MenuItems { get; } = [];

    /// <summary>Deleted entries and settings, pinned to the bottom of the sidebar.</summary>
    public ObservableCollection<object> FooterItems { get; } = [];

    /// <summary>A <see cref="NavItem"/>; object because NavigationView also hands out headers.</summary>
    [ObservableProperty]
    public partial object? SelectedNav { get; set; }

    /// <summary>The page heading: one item, or "Settings › page" on a settings page.</summary>
    public ObservableCollection<string> Breadcrumbs { get; } = [];

    partial void OnSelectedNavChanged(object? value)
    {
        if (value is NavItem { ShowsEntries: true } item)
            Passwords.SetFilter(item);
        SetHeader(null);
    }

    public void SetHeader(string? settingsPage)
    {
        Breadcrumbs.Clear();
        if (SelectedNav is NavItem item)
            Breadcrumbs.Add(item.Name);
        if (settingsPage is not null)
            Breadcrumbs.Add(settingsPage);
    }

    [RelayCommand]
    private async Task AddGroupAsync()
    {
        if (await Dialogs.EditGroupAsync(null) is not { } group)
            return;
        Groups.Add(group);
        var item = new NavItem(group, EditGroupCommand, DeleteGroupCommand);
        MenuItems.Insert(MenuItems.IndexOf(AddGroupAction), item);
        Passwords.RefreshGroups();
        SelectedNav = item;
    }

    [RelayCommand]
    private async Task EditGroupAsync(NavItem? item)
    {
        if (item?.Group is not { } old || await Dialogs.EditGroupAsync(old) is not { } group)
            return;
        Groups[Groups.IndexOf(old)] = group;
        item.Update(group);
        Passwords.RefreshGroups();
        if (SelectedNav == item)
            SetHeader(null);
    }

    [RelayCommand]
    private async Task DeleteGroupAsync(NavItem? item)
    {
        if (item?.Group is not { } group)
            return;
        if (!await Dialogs.ConfirmAsync(L.Get("DeletePasswordGroup"),
                L.Format("DeletePasswordGroupConfirmation", group.Name), L.Get("Delete")))
            return;
        foreach (var entry in Passwords.Entries.Where(e => e.GroupId == group.Id))
            entry.GroupId = null;
        Groups.Remove(group);
        if (SelectedNav == item)
            SelectedNav = AllPasswords;
        MenuItems.Remove(item);
        Passwords.RefreshGroups();
    }
}
