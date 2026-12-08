using CommunityToolkit.Mvvm.Messaging;
using Erapkey.Core.Helpers;
using Erapkey.Core.Models;
using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.ViewModels;
using Erapkey.WinUI.Views;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using System.ComponentModel;
using Windows.ApplicationModel.DataTransfer;
using WinRT.Interop;

namespace Erapkey.WinUI;

public sealed partial class MainWindow : Window, IDialogService
{
    private static readonly Dictionary<Type, string> SettingsPages = new()
    {
        [typeof(AppearancePage)] = "Appearance",
        [typeof(SecurityPage)] = "Security",
        [typeof(CloudSyncPage)] = "CloudSync",
        [typeof(AboutPage)] = "About",
    };

    private readonly DispatcherQueueTimer _statusTimer;

    public MainWindow(MainViewModel viewModel, StartupOptions options)
    {
        ViewModel = viewModel;
        ViewModel.Dialogs = this;
        InitializeComponent();

        Title = Constants.DisplayName;
        AppTitleBar.Title = Constants.DisplayName;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "pass-man.ico"));
        PlaceWindow();

        _statusTimer = DispatcherQueue.CreateTimer();
        _statusTimer.Interval = TimeSpan.FromSeconds(2.5);
        _statusTimer.Tick += (_, _) => { _statusTimer.Stop(); Status.IsOpen = false; };

        WeakReferenceMessenger.Default.Register<MainWindow, CopyRequest>(this, static (w, m) => w.Copy(m.Text));
        WeakReferenceMessenger.Default.Register<MainWindow, StatusRequest>(this, static (w, m) => w.ShowStatus(m.Text));
        Closed += (_, _) => WeakReferenceMessenger.Default.UnregisterAll(this);

        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ViewModel.Settings.PropertyChanged += Settings_PropertyChanged;
        ApplyTheme();
        Start(options);
    }

    public MainViewModel ViewModel { get; }

    private void Start(StartupOptions options)
    {
        var category = options.Category switch
        {
            "logins" => CredentialType.Login,
            "sshkeys" => CredentialType.SshKey,
            "cards" => CredentialType.Card,
            "hosts" => CredentialType.Host,
            _ => (CredentialType?)null
        };
        if (category is not null)
            ViewModel.SelectedNav = ViewModel.MenuItems.OfType<NavItem>().First(i => i.Category == category);

        switch (options.Page)
        {
            case "trash":
                ViewModel.SelectedNav = ViewModel.TrashItem;
                break;
            case "settings" or "appearance" or "security" or "sync" or "about":
                ViewModel.SelectedNav = ViewModel.SettingsItem;
                Show(ViewModel.SelectedNav);
                Type? page = options.Page switch
                {
                    "appearance" => typeof(AppearancePage),
                    "security" => typeof(SecurityPage),
                    "sync" => typeof(CloudSyncPage),
                    "about" => typeof(AboutPage),
                    _ => null
                };
                if (page is not null)
                    ContentFrame.Navigate(page, null, new SuppressNavigationTransitionInfo());
                return;
        }

        Show(ViewModel.SelectedNav);
        if (options.Dialog == "group")
            Root.Loaded += (_, _) => ViewModel.AddGroupCommand.Execute(null);
        var passwords = ViewModel.Passwords;
        if (options.New)
            passwords.NewItemCommand.Execute(nameof(CredentialType.Login));
        else if (options.Edit || ViewModel.SelectedNav is NavItem { ShowsEntries: true })
        {
            passwords.Selected = passwords.Groups.SelectMany(g => g)
                .FirstOrDefault(e => options.Select is null || e.Name == options.Select);
            if (options.Edit)
                passwords.EditCommand.Execute(null);
        }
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
        if (CurrentPage != page)
            ContentFrame.Navigate(page, null, new EntranceNavigationTransitionInfo());
        else
            ViewModel.SetHeader(null);
    }

    private void Navigation_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer?.DataContext is NavAction action)
            action.Command.Execute(null);
        // Settings again from one of its pages goes back to the list of settings.
        else if (args.InvokedItemContainer?.DataContext == ViewModel.SettingsItem
                 && CurrentPage != typeof(SettingsPage))
            ContentFrame.Navigate(typeof(SettingsPage), null,
                new SlideNavigationTransitionInfo { Effect = SlideNavigationTransitionEffect.FromLeft });
    }

    private void Header_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Index == 0 && CurrentPage is { } page && SettingsPages.ContainsKey(page))
            ContentFrame.Navigate(typeof(SettingsPage), null,
                new SlideNavigationTransitionInfo { Effect = SlideNavigationTransitionEffect.FromLeft });
    }

    private void ContentFrame_Navigated(object sender, NavigationEventArgs e) =>
        ViewModel.SetHeader(SettingsPages.TryGetValue(e.SourcePageType, out var key) ? L.Get(key) : null);

    private void Settings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SettingsViewModel.Theme):
                ApplyTheme();
                break;
            case nameof(SettingsViewModel.LanguageIndex):
                var settings = ViewModel.Settings;
                DispatcherQueue.TryEnqueue(() => App.Current.ChangeLanguage(settings.LanguageIndex, settings.Theme));
                break;
        }
    }

    private void ApplyTheme()
    {
        var theme = ViewModel.Settings.Theme;
        Root.RequestedTheme = theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        AppWindow.TitleBar.PreferredTheme = theme switch
        {
            AppTheme.Light => TitleBarTheme.Light,
            AppTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode
        };
    }

    /// <summary>The WPF window's size, centred on the screen, in physical pixels.</summary>
    private void PlaceWindow()
    {
        var scale = GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
        int Px(double dips) => (int)Math.Round(dips * scale);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Px(640);
            presenter.PreferredMinimumHeight = Px(360);
        }

        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = Math.Min(Px(1000), area.Width);
        var height = Math.Min(Px(660), area.Height);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(
            area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private void Copy(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
        ShowStatus(L.Get("TextCopied"));
    }

    public void ShowStatus(string message)
    {
        Status.Message = message;
        Status.IsOpen = true;
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    public async Task<bool> ConfirmAsync(string title, string message, string primaryButton)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = primaryButton,
            CloseButtonText = L.Get("Cancel"),
            DefaultButton = ContentDialogButton.Close
        };
        return await ShowDialogAsync(dialog) == ContentDialogResult.Primary;
    }

    public async Task<PasswordGroup?> EditGroupAsync(PasswordGroup? group)
    {
        var dialog = new GroupDialog(group);
        return await ShowDialogAsync(dialog) == ContentDialogResult.Primary ? dialog.Result : null;
    }

    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        dialog.XamlRoot = Root.XamlRoot;
        // A dialog opens in the popup layer and does not inherit the theme chosen in settings.
        dialog.RequestedTheme = Root.ActualTheme;
        dialog.Style ??= (Style)Application.Current.Resources["DefaultContentDialogStyle"];
        return await dialog.ShowAsync();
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
