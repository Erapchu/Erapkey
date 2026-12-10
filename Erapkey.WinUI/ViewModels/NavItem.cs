using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Erapkey.Core.Models;
using Erapkey.WinUI.Helpers;

namespace Erapkey.WinUI.ViewModels;

public enum NavKind { All, Category, Group, Trash, Settings }

/// <summary>An item of the sidebar: all entries, a category, a password group, the trash or settings.</summary>
public sealed partial class NavItem : ObservableObject
{
    public NavItem(NavKind kind, string nameKey, string glyph, CredentialType? category = null)
    {
        Kind = kind;
        Name = L.Get(nameKey);
        Glyph = glyph;
        Category = category;
    }

    public NavItem(PasswordGroup group, IRelayCommand<NavItem> edit, IRelayCommand<NavItem> delete)
    {
        Kind = NavKind.Group;
        Group = group;
        Name = group.Name;
        Glyph = group.Icon;
        EditCommand = edit;
        DeleteCommand = delete;
    }

    public NavKind Kind { get; }
    public CredentialType? Category { get; }

    [ObservableProperty]
    public partial PasswordGroup? Group { get; private set; }

    [ObservableProperty]
    public partial string Name { get; private set; }

    [ObservableProperty]
    public partial string Glyph { get; private set; }

    /// <summary>An attention dot, e.g. on Settings when an update is ready.</summary>
    [ObservableProperty]
    public partial bool HasBadge { get; set; }

    public IRelayCommand<NavItem>? EditCommand { get; }
    public IRelayCommand<NavItem>? DeleteCommand { get; }

    public bool ShowsEntries => Kind is NavKind.All or NavKind.Category or NavKind.Group;

    /// <summary>For <c>CommandParameter</c> in templates.</summary>
    public NavItem Self => this;

    public override string ToString() => Name;

    public void Update(PasswordGroup group)
    {
        Group = group;
        Name = group.Name;
        Glyph = group.Icon;
    }
}

/// <summary>A section header of the sidebar.</summary>
public sealed class NavHeader(string title)
{
    public string Title { get; } = title;
}

/// <summary>A sidebar row that runs a command instead of being selected, such as "Add group".</summary>
public sealed class NavAction(string title, string glyph, IRelayCommand command)
{
    public string Title { get; } = title;
    public string Glyph { get; } = glyph;
    public IRelayCommand Command { get; } = command;
}
