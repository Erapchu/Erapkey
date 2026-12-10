using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Views;

public sealed partial class TrashPage : Page
{
    public TrashPage()
    {
        InitializeComponent();
        // Expired entries go and the list is read again each time the page opens.
        Loaded += async (_, _) =>
        {
            ItemsList.ItemsSource = ViewModel.Items;
            await ViewModel.RefreshAsync();
        };
        // Every visit makes a new page over the one shared list. A repeater of a page that has left keeps listening
        // to it, and rebuilding its items off screen when the next visit refills the list crashes WinUI.
        Unloaded += (_, _) => ItemsList.ItemsSource = null;
    }

    public TrashViewModel ViewModel { get; } = App.Main.Trash;

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrashItem item)
            ViewModel.RestoreCommand.Execute(item);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrashItem item)
            ViewModel.DeleteCommand.Execute(item);
    }
}
