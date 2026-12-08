using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.ComponentModel;

namespace Erapkey.WinUI.Views;

public sealed partial class PasswordsPage : Page
{
    private readonly DispatcherQueueTimer _timer;
    private bool _syncing;

    public PasswordsPage()
    {
        InitializeComponent();
        ShowGroups();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;

        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => ViewModel.Tick();
        Loaded += (_, _) => { SyncSelection(); ViewModel.Tick(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    public PasswordsViewModel ViewModel { get; } = App.Main.Passwords;

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PasswordsViewModel.Groups):
                ShowGroups();
                SyncSelection();
                break;
            case nameof(PasswordsViewModel.Selected):
                SyncSelection();
                ViewModel.Tick();
                break;
        }
    }

    /// <summary>A new source makes a new view, so the list takes it each time.</summary>
    private void ShowGroups()
    {
        _syncing = true;
        EntriesSource.Source = ViewModel.Groups;
        EntriesList.ItemsSource = EntriesSource.View;
        _syncing = false;
    }

    /// <summary>The list follows the view model; a rebuilt list must not clear the selection.</summary>
    private void SyncSelection()
    {
        if (EntriesList.SelectedItem == ViewModel.Selected)
            return;
        _syncing = true;
        EntriesList.SelectedItem = ViewModel.Selected;
        _syncing = false;
        if (ViewModel.Selected is { } selected)
            EntriesList.ScrollIntoView(selected);
    }

    private void EntriesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing)
            ViewModel.Selected = EntriesList.SelectedItem as EntryViewModel;
    }

    private void EditEntry_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is EntryViewModel entry)
            ViewModel.EditEntry(entry);
    }

    private async void DeleteEntry_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is EntryViewModel entry)
            await ViewModel.DeleteEntryAsync(entry);
    }
}
