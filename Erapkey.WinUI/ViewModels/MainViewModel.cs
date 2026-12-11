using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Erapkey.Core.Settings;
using Erapkey.WinUI.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Collections.ObjectModel;

namespace Erapkey.WinUI.ViewModels;

/// <summary>The unlocked vault: the sidebar, the page header and the pages' view models. One per unlock.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    public static int TrashRetentionDays => (int)PasswordVault.TrashRetention.TotalDays;

    private readonly CredentialsCryptoService _vault;

    public MainViewModel(IServiceProvider services)
    {
        Services = services;
        _vault = services.GetRequiredService<CredentialsCryptoService>();
        var loggers = services.GetRequiredService<ILoggerFactory>();
        Passwords = new PasswordsViewModel(this, _vault, services.GetRequiredService<AppSettingsService>(),
            services.GetRequiredService<SshAgentServer>(), loggers.CreateLogger<PasswordsViewModel>());
        Trash = new TrashViewModel(this, _vault, loggers.CreateLogger<TrashViewModel>());
        Settings = new SettingsViewModel(this, services);

        AllPasswords = new NavItem(NavKind.All, "AllPasswords", "");
        TrashItem = new NavItem(NavKind.Trash, "Trash", "");
        SettingsItem = new NavItem(NavKind.Settings, "Settings", "");
        AddGroupAction = new NavAction(L.Get("AddPasswordGroup"), "", AddGroupCommand);

        MenuItems.Add(AllPasswords);
        MenuItems.Add(new NavHeader(L.Get("Categories")));
        MenuItems.Add(new NavItem(NavKind.Category, "CategoryLogins", "", CredentialType.Login));
        MenuItems.Add(new NavItem(NavKind.Category, "CategorySshKeys", "", CredentialType.SshKey));
        MenuItems.Add(new NavItem(NavKind.Category, "CategoryCards", "", CredentialType.Card));
        MenuItems.Add(new NavItem(NavKind.Category, "CategoryHosts", "", CredentialType.Host));
        MenuItems.Add(GroupsHeader);
        MenuItems.Add(AddGroupAction);
        FooterItems.Add(TrashItem);
        FooterItems.Add(SettingsItem);
        RefreshGroupItems();

        SettingsItem.HasBadge = Settings.IsUpdateReady;
        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.IsUpdateReady))
                SettingsItem.HasBadge = Settings.IsUpdateReady;
        };
        SelectedNav = AllPasswords;
    }

    /// <summary>The services of this unlock.</summary>
    public IServiceProvider Services { get; }

    /// <summary>Set by the shell before anything can ask for a dialog.</summary>
    public IDialogService Dialogs { get; set; } = null!;

    public PasswordsViewModel Passwords { get; }
    public TrashViewModel Trash { get; }
    public SettingsViewModel Settings { get; }

    public NavItem AllPasswords { get; }
    public NavItem TrashItem { get; }
    public NavItem SettingsItem { get; }
    private NavAction AddGroupAction { get; }
    private NavHeader GroupsHeader { get; } = new(L.Get("PasswordGroups"));

    /// <summary>All entries, categories and groups; scrolls in the sidebar.</summary>
    public ObservableCollection<object> MenuItems { get; } = [];

    /// <summary>Deleted entries and settings, pinned to the bottom of the sidebar.</summary>
    public ObservableCollection<object> FooterItems { get; } = [];

    /// <summary>A <see cref="NavItem"/>; object because NavigationView also hands out headers.</summary>
    [ObservableProperty]
    public partial object? SelectedNav { get; set; }

    /// <summary>The page heading: one item, or "Settings › page" on a settings page.</summary>
    public ObservableCollection<string> Breadcrumbs { get; } = [];

    /// <summary>The entry lists (all, categories, groups) have no heading: the list starts at the top, the sidebar names the page.</summary>
    [ObservableProperty]
    public partial bool HasHeader { get; private set; }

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
        HasHeader = SelectedNav is not NavItem { ShowsEntries: true };
    }

    /// <summary>The sidebar items of the password groups, in the vault's order, before "Add group".</summary>
    private void RefreshGroupItems()
    {
        var groups = _vault.PasswordGroups;
        var items = MenuItems.OfType<NavItem>().Where(i => i.Kind == NavKind.Group).ToList();
        foreach (var item in items.Where(i => groups.All(g => g.Id != i.Group!.Id)))
        {
            if (SelectedNav == item)
                SelectedNav = AllPasswords;
            MenuItems.Remove(item);
        }

        var first = MenuItems.IndexOf(GroupsHeader) + 1;
        for (var position = 0; position < groups.Count; position++)
        {
            var group = groups[position];
            var item = MenuItems.OfType<NavItem>().FirstOrDefault(i => i.Group?.Id == group.Id);
            if (item is null)
            {
                MenuItems.Insert(first + position, new NavItem(group, EditGroupCommand));
                continue;
            }

            item.Update(group);
            var at = MenuItems.IndexOf(item);
            if (at != first + position)
                MenuItems.Move(at, first + position);
        }

        if (SelectedNav is NavItem { Kind: NavKind.Group })
            SetHeader(null);
    }

    /// <summary>After a sync or a backup restore changed the vault: the list, the groups and the trash show it again.</summary>
    public async Task ReloadVaultAsync()
    {
        RefreshGroupItems();
        await Passwords.ReloadAsync();
        await Trash.RefreshAsync();
    }

    public NavItem? FindGroupItem(Guid? groupId) =>
        groupId is null ? AllPasswords : MenuItems.OfType<NavItem>().FirstOrDefault(i => i.Group?.Id == groupId);

    [RelayCommand]
    private async Task AddGroupAsync()
    {
        if (await Dialogs.EditGroupAsync(null) is not { } group)
            return;
        if (!await Passwords.SaveGroupAsync(group, isNew: true))
            return;
        RefreshGroupItems();
        // The new group is shown.
        SelectedNav = FindGroupItem(group.Id);
    }

    [RelayCommand]
    private async Task EditGroupAsync(NavItem? item)
    {
        if (item?.Group is not { } old || await Dialogs.EditGroupAsync(old) is not { } group)
            return;
        if (await Passwords.SaveGroupAsync(group, isNew: false))
            RefreshGroupItems();
    }

    /// <summary>Deletes the group without asking: the sidebar asks first, in a flyout at the group.</summary>
    public async Task DeleteGroupAsync(NavItem item)
    {
        if (item.Group is { } group && await Passwords.DeleteGroupAsync(group))
            RefreshGroupItems();
    }
}
