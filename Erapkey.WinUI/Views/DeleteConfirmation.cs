using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Erapkey.WinUI.Views;

/// <summary>Asks before something is deleted: a flyout at the delete button, the list row or the sidebar item.</summary>
public static class DeleteConfirmation
{
    /// <summary>An entry, before it moves to Deleted.</summary>
    public static void Show(FrameworkElement anchor, EntryViewModel entry, PasswordsViewModel passwords)
    {
        if (!passwords.CanDelete)
            return;
        Show(anchor, L.Format("DeleteEntryQuestion", entry.Name), PasswordsViewModel.MoveToTrashHint,
            () => passwords.DeleteEntryAsync(entry));
    }

    /// <summary>The question in bold, a line on what happens next, and "Yes, delete", which runs <paramref name="delete"/>.</summary>
    public static void Show(FrameworkElement anchor, string question, string hint, Func<Task> delete,
        FlyoutPlacementMode placement = FlyoutPlacementMode.Bottom)
    {
        var flyout = new Flyout { Placement = placement };
        var confirm = new Button { Content = L.Get("YesDelete") };
        confirm.Click += async (_, _) =>
        {
            flyout.Hide();
            await delete();
        };

        flyout.Content = new StackPanel
        {
            MaxWidth = 320,
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = question,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap
                },
                new TextBlock
                {
                    Text = hint,
                    Style = (Style)Application.Current.Resources["SecondaryTextStyle"]
                },
                confirm
            }
        };
        flyout.ShowAt(anchor);
    }
}
