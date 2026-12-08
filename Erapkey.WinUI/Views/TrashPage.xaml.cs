using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Views;

public sealed partial class TrashPage : Page
{
    public TrashPage() => InitializeComponent();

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
