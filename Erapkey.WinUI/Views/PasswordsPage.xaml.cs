using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using System.ComponentModel;
using VirtualKey = Windows.System.VirtualKey;

namespace Erapkey.WinUI.Views;

public sealed partial class PasswordsPage : Page
{
    private readonly DispatcherQueueTimer _timer;
    private bool _syncing;
    private TransitionCollection? _rowTransitions;
    // The entry whose row menu is open.
    private EntryViewModel? _menuEntry;

    public PasswordsPage()
    {
        InitializeComponent();
        ShowGroups();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;

        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => ViewModel.Tick();
        Loaded += (_, _) =>
        {
            // Rows slide in and out as entries are added, deleted or found, unless animations are off in the settings.
            _rowTransitions ??= EntriesList.ItemContainerTransitions;
            EntriesList.ItemContainerTransitions = App.Current.Settings.AnimationsEnabled ? _rowTransitions : new TransitionCollection();
            ApplyPaneRatio();
            SyncSelection();
            ViewModel.Tick();
            _timer.Start();
        };
        Unloaded += (_, _) =>
        {
            _timer.Stop();
            SavePaneRatio();
        };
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
            case nameof(PasswordsViewModel.Displayed):
                // Rows changed in place: a removed or moved row lost its selection.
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

        if (EntriesList.SelectedItem is not EntryViewModel selected)
            return;

        // Let the grouped panel lay out the changes first. ScrollIntoView while they are pending
        // can recycle the other visible rows, even if the selected entry is already on screen.
        EntriesList.UpdateLayout();
        if (EntriesList.ContainerFromItem(selected) is UIElement row)
            row.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = App.Current.Settings.AnimationsEnabled });
        else
            EntriesList.ScrollIntoView(selected);
    }

    private void EntriesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && !ViewModel.IsUpdatingList)
            ViewModel.Selected = EntriesList.SelectedItem as EntryViewModel;
    }

    /// <summary>Up and Down in the search box move through the list, as in the WPF client.</summary>
    private void SearchBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var delta = e.Key switch
        {
            VirtualKey.Down => 1,
            VirtualKey.Up => -1,
            _ => 0
        };
        if (delta != 0 && ViewModel.MoveSelection(delta))
            e.Handled = true;
    }

    private void NewItem_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.FilterCategory is { } type)
            ViewModel.NewItemCommand.Execute(type.ToString());
    }

    /// <summary>
    /// Opens the row menu for the row under the pointer, wherever on the row it is: the menu used to sit on the
    /// row's content and missed clicks on its empty parts. A request outside the rows (a header) opens nothing.
    /// </summary>
    private void EntriesList_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        var element = e.OriginalSource as DependencyObject;
        while (element is not null and not ListViewItem)
            element = VisualTreeHelper.GetParent(element);
        if (element is not ListViewItem row || EntriesList.ItemFromContainer(row) is not EntryViewModel entry)
            return;

        e.Handled = true;
        _menuEntry = entry;
        FillMoveToGroupMenu(entry);
        // A key press (Shift+F10, the menu key) has no position: the menu then opens at the row.
        var options = new FlyoutShowOptions();
        if (e.TryGetPosition(row, out var point))
            options.Position = point;
        // The field the XAML compiler made: in a Native AOT build, Resources["RowMenu"] does not cast to MenuFlyout.
        RowMenu.ShowAt(row, options);
    }

    private void EditEntry_Click(object sender, RoutedEventArgs e)
    {
        if (_menuEntry is { } entry)
            ViewModel.EditEntry(entry);
    }

    /// <summary>
    /// "Move to group": "No group" and the groups, the entry's own one checked. Hidden while there are no groups.
    /// </summary>
    private void FillMoveToGroupMenu(EntryViewModel entry)
    {
        var options = ViewModel.GroupOptions;
        MoveToGroupMenu.Items.Clear();
        MoveToGroupMenu.Visibility = options.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        MoveToGroupMenu.IsEnabled = !ViewModel.IsEditing && !ViewModel.IsSavingGroups;
        foreach (var option in options)
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = option.Name,
                GroupName = "MoveToGroup",
                IsChecked = option.Id == entry.GroupId,
            };
            if (!string.IsNullOrEmpty(option.Icon))
                item.Icon = new FontIcon { Glyph = option.Icon };
            var groupId = option.Id;
            item.Click += async (_, _) => await ViewModel.MoveToGroupAsync(new[] { entry.Id }, groupId);
            MoveToGroupMenu.Items.Add(item);
        }
    }

    private void DeleteEntry_Click(object sender, RoutedEventArgs e)
    {
        if (_menuEntry is not { } entry)
            return;
        ViewModel.Selected = entry;
        // The question shows at the row the context menu was opened on.
        if (EntriesList.ContainerFromItem(entry) is FrameworkElement row)
            DeleteConfirmation.Show(row, entry, ViewModel);
    }

    #region Splitter

    /// <summary>The share of the width the details take, as saved by either client.</summary>
    private void ApplyPaneRatio()
    {
        var ratio = ViewModel.DetailsPaneRatio;
        if (ratio is <= 0 or >= 1)
            return;
        ListColumn.Width = new GridLength(1 - ratio, GridUnitType.Star);
        DetailsColumn.Width = new GridLength(ratio, GridUnitType.Star);
    }

    private void Splitter_Resized(object? sender, EventArgs e) => SavePaneRatio();

    private void SavePaneRatio()
    {
        var list = ListColumn.ActualWidth;
        var details = DetailsColumn.ActualWidth;
        if (list > 0 && details > 0)
            _ = ViewModel.SaveDetailsPaneRatioAsync(Math.Round(details / (list + details), 3));
    }

    #endregion
}
