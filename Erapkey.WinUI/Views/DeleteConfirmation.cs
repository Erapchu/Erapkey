using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Erapkey.WinUI.Views;

/// <summary>Asks before an entry moves to Deleted: a flyout at the delete button or the list row.</summary>
public static class DeleteConfirmation
{
    public static void Show(FrameworkElement anchor, EntryViewModel entry, PasswordsViewModel passwords)
    {
        if (!passwords.CanDelete)
            return;

        var flyout = new Flyout { Placement = FlyoutPlacementMode.Bottom };
        var confirm = new Button { Content = L.Get("YesDelete") };
        confirm.Click += async (_, _) =>
        {
            flyout.Hide();
            await passwords.DeleteEntryAsync(entry);
        };

        flyout.Content = new StackPanel
        {
            MaxWidth = 320,
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = L.Format("DeleteEntryQuestion", entry.Name),
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap
                },
                new TextBlock
                {
                    Text = PasswordsViewModel.MoveToTrashHint,
                    Style = (Style)Application.Current.Resources["SecondaryTextStyle"]
                },
                confirm
            }
        };
        flyout.ShowAt(anchor);
    }
}
