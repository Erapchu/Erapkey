using CommunityToolkit.Mvvm.Messaging;
using Erapkey.Core.Models;
using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.Services;
using Erapkey.WinUI.ViewModels;
using Erapkey.Windows.Clipboard;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using System.ComponentModel;

namespace Erapkey.WinUI.Views;

/// <summary>The unlocked vault: the sidebar (all entries, categories, groups, deleted items, settings) and its pages.</summary>
public sealed partial class ShellView : UserControl, IDialogService
{
    private static readonly Dictionary<Type, string> SettingsPages = new()
    {
        [typeof(AppearancePage)] = "Appearance",
        [typeof(SecurityPage)] = "Security",
        [typeof(CloudSyncPage)] = "CloudSync",
        [typeof(AboutPage)] = "About",
    };

    private readonly DialogService _dialogs;
    private readonly DispatcherQueueTimer _statusTimer;

    public ShellView(MainViewModel viewModel, DialogService dialogs, bool openSettings)
    {
        ViewModel = viewModel;
        ViewModel.Dialogs = this;
        _dialogs = dialogs;
        InitializeComponent();

        _statusTimer = DispatcherQueue.CreateTimer();
        _statusTimer.Interval = TimeSpan.FromSeconds(2.5);
        _statusTimer.Tick += (_, _) => { _statusTimer.Stop(); Status.IsOpen = false; };

        WeakReferenceMessenger.Default.Register<ShellView, CopyRequest>(this, static (v, m) => v.Copy(m.Text));
        WeakReferenceMessenger.Default.Register<ShellView, StatusRequest>(this, static (v, m) => v.ShowStatus(m.Text));
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ViewModel.Settings.PropertyChanged += Settings_PropertyChanged;
        Unloaded += (_, _) => Detach();
        // The mouse back button; pages may mark the press handled.
        AddHandler(PointerPressedEvent, new PointerEventHandler(Shell_PointerPressed), true);

        if (openSettings)
        {
            // After a language change: the settings list, where the language was picked.
            ViewModel.SelectedNav = ViewModel.SettingsItem;
            ContentFrame.Navigate(typeof(SettingsPage), null, new SuppressNavigationTransitionInfo());
        }
        else
        {
            Show(ViewModel.SelectedNav);
        }
    }

    public MainViewModel ViewModel { get; }

    /// <summary>Stops listening when the vault locks or the language changes.</summary>
    private void Detach()
    {
        _statusTimer.Stop();
        WeakReferenceMessenger.Default.UnregisterAll(this);
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        ViewModel.Settings.PropertyChanged -= Settings_PropertyChanged;
        ViewModel.Settings.Detach();
    }

    /// <summary>Selects an entry asked for by the browser extension.</summary>
    public void SelectEntry(Guid entryId)
    {
        if (ViewModel.Passwords.IsEditing)
            return;
        ViewModel.SelectedNav = ViewModel.AllPasswords;
        _ = ViewModel.Passwords.SelectEntryAsync(entryId);
    }

    /// <summary>The group an entry dropped on this sidebar item goes to: "All" takes it out of its group.</summary>
    private bool TryGetDropGroup(object sender, out Guid? groupId)
    {
        groupId = null;
        switch (ItemOf(sender as DependencyObject))
        {
            case NavItem { Kind: NavKind.All }:
                return true;
            case NavItem { Kind: NavKind.Group, Group: { } group }:
                groupId = group.Id;
                return true;
            default:
                return false;
        }
    }

    private void Nav_DragOver(object sender, DragEventArgs e)
    {
        var ids = PasswordsPage.DraggedEntryIds(e.DataView);
        e.AcceptedOperation = ids is not null && TryGetDropGroup(sender, out var groupId)
            && ViewModel.Passwords.CanMoveToGroup(ids, groupId)
            ? global::Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move
            : global::Windows.ApplicationModel.DataTransfer.DataPackageOperation.None;
    }

    private async void Nav_Drop(object sender, DragEventArgs e)
    {
        if (PasswordsPage.DraggedEntryIds(e.DataView) is { } ids && TryGetDropGroup(sender, out var groupId))
            await ViewModel.Passwords.MoveToGroupAsync(ids, groupId);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SelectedNav))
            Show(ViewModel.SelectedNav);
    }

    /// <summary>
    /// The page on screen. Frame.CurrentSourcePageType stays null while
    /// IsNavigationStackEnabled is off, so the page's own type is used.
    /// </summary>
    private Type? CurrentPage => ContentFrame.Content?.GetType();

    private void Show(object? item)
    {
        if (item is not NavItem nav)
            return;
        var page = nav.Kind switch
        {
            NavKind.Trash => typeof(TrashPage),
            NavKind.Settings => typeof(SettingsPage),
            _ => typeof(PasswordsPage)
        };
        // Categories and groups share one page that filters its list, as in the WPF window.
        if (CurrentPage == page)
        {
            ViewModel.SetHeader(null);
            return;
        }
        // Between the entries, Deleted and the settings it drills in, as the WinUI Gallery does.
        NavigationTransitionInfo transition = AreaOf(page) != AreaOf(CurrentPage)
            ? new DrillInNavigationTransitionInfo()
            : new EntranceNavigationTransitionInfo();
        ContentFrame.Navigate(page, null, Ui.Transition(transition));
    }

    /// <summary>The part of the window a page belongs to: the settings with their pages, Deleted, or the entries.</summary>
    private static NavKind AreaOf(Type? page) =>
        page == typeof(SettingsPage) || (page is not null && SettingsPages.ContainsKey(page)) ? NavKind.Settings
        : page == typeof(TrashPage) ? NavKind.Trash
        : NavKind.All;

    /// <summary>
    /// The sidebar entry behind a container. The items' DataContext stays null (their templates use x:Bind),
    /// and ItemInvoked hands out the item's text, so the NavigationView maps the container back.
    /// </summary>
    private object? ItemOf(DependencyObject? container) =>
        container is null ? null : Navigation.MenuItemFromContainer(container);

    private void Navigation_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        var item = ItemOf(args.InvokedItemContainer);
        if (item is NavAction action)
            action.Command.Execute(null);
        // Settings again from one of its pages slides back to the list of settings. From any other page,
        // the selection change drills into it, as into Deleted.
        else if (item == ViewModel.SettingsItem
                 && CurrentPage is { } page && SettingsPages.ContainsKey(page))
            ContentFrame.Navigate(typeof(SettingsPage), null,
                Ui.Transition(new SlideNavigationTransitionInfo { Effect = SlideNavigationTransitionEffect.FromLeft }));
    }

    /// <summary>The mouse back button on a settings page goes back to the list of settings, as in the WPF window.</summary>
    private void Shell_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsXButton1Pressed)
            return;
        if (CurrentPage is { } page && SettingsPages.ContainsKey(page))
        {
            ContentFrame.Navigate(typeof(SettingsPage), null,
                Ui.Transition(new SlideNavigationTransitionInfo { Effect = SlideNavigationTransitionEffect.FromLeft }));
            e.Handled = true;
        }
    }

    private void Header_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Index == 0 && CurrentPage is { } page && SettingsPages.ContainsKey(page))
            ContentFrame.Navigate(typeof(SettingsPage), null,
                Ui.Transition(new SlideNavigationTransitionInfo { Effect = SlideNavigationTransitionEffect.FromLeft }));
    }

    private void ContentFrame_Navigated(object sender, NavigationEventArgs e) =>
        ViewModel.SetHeader(SettingsPages.TryGetValue(e.SourcePageType, out var key) ? L.Get(key) : null);

    private void Settings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SettingsViewModel.Theme):
                App.Current.Window.ApplyTheme(ViewModel.Settings.Theme);
                break;
            case nameof(SettingsViewModel.LanguageIndex):
                var language = ViewModel.Settings.Language;
                DispatcherQueue.TryEnqueue(() => App.Current.ChangeLanguage(language));
                break;
        }
    }

    /// <summary>Copies through the Windows clipboard helper: kept out of the history, cleared after 30 s.</summary>
    public void Copy(string text)
    {
        WindowsClipboard.SetText(text);
        ShowStatus(L.Get("TextCopied"));
    }

    public void ShowStatus(string message)
    {
        Status.Message = message;
        Status.IsOpen = true;
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    public Task<bool> ConfirmAsync(string title, string message, string primaryButton) =>
        _dialogs.ConfirmAsync(title, message, primaryButton);

    public async Task EditEntryAsync(PasswordsViewModel passwords)
    {
        await _dialogs.ShowAsync(new EntryEditorDialog(passwords));
        // Closed without saving, by a lock, or never shown: the draft goes.
        if (passwords.IsEditing && !passwords.IsSavingEdit)
            passwords.CancelEditCommand.Execute(null);
    }

    public async Task<PasswordGroup?> EditGroupAsync(PasswordGroup? group)
    {
        var dialog = new GroupDialog(group);
        return await _dialogs.ShowAsync(dialog) == ContentDialogResult.Primary ? dialog.Result : null;
    }
}

/// <summary>Picks the sidebar template: an item, a group (with a context menu), a header or an action.</summary>
public sealed partial class NavTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Item { get; set; }
    public DataTemplate? Group { get; set; }
    public DataTemplate? Header { get; set; }
    public DataTemplate? Action { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        NavItem { Kind: NavKind.Group } => Group,
        NavItem => Item,
        NavHeader => Header,
        NavAction => Action,
        _ => null
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
