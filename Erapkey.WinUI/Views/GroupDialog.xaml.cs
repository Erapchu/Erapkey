using Erapkey.Core.Models;
using Erapkey.WinUI.Helpers;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Views;

public sealed record GroupIconOption(string Glyph, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Adds a password group or edits one.</summary>
public sealed partial class GroupDialog : ContentDialog
{
    private static readonly (int Glyph, string Key)[] IconKeys =
    [
        (0xE8B7, "GroupIconFolder"), (0xE821, "GroupIconWork"), (0xE80F, "GroupIconHome"), (0xE734, "GroupIconFavorites"),
        (0xE968, "GroupIconServers"), (0xE8C7, "GroupIconFinance"), (0xE7BF, "GroupIconShopping"), (0xE806, "GroupIconTravel"),
        (0xE774, "GroupIconInternet"), (0xE8D4, "GroupIconBooks"), (0xE7FC, "GroupIconGames"), (0xE8D6, "GroupIconMusic"),
        (0xE8BD, "GroupIconMessages"), (0xE771, "GroupIconContacts"), (0xE790, "GroupIconIdeas"), (0xEB05, "GroupIconEducation"),
        (0xEB51, "GroupIconHealth"), (0xEB9F, "GroupIconPhotos"),
    ];

    private readonly PasswordGroup? _group;

    public GroupDialog(PasswordGroup? group)
    {
        _group = group;
        InitializeComponent();
        Title = L.Get(group is null ? "AddPasswordGroup" : "EditPasswordGroup");
        var icons = IconKeys.Select(i => new GroupIconOption(char.ConvertFromUtf32(i.Glyph), L.Get(i.Key))).ToList();
        Icons.ItemsSource = icons;
        Icons.SelectedItem = icons.FirstOrDefault(i => i.Glyph == group?.Icon) ?? icons[0];
        NameBox.Text = group?.Name ?? "";
        IsPrimaryButtonEnabled = NameBox.Text.Trim().Length > 0;
    }

    public PasswordGroup? Result => NameBox.Text.Trim() is { Length: > 0 } name
        ? new PasswordGroup(_group?.Id ?? Guid.NewGuid(), name, ((GroupIconOption?)Icons.SelectedItem)?.Glyph ?? "")
        : null;

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e) =>
        IsPrimaryButtonEnabled = NameBox.Text.Trim().Length > 0;
}
