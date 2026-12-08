using Erapkey.Core.Helpers;
using Erapkey.Core.Settings;
using Erapkey.WinUI.Services;
using Erapkey.WinUI.ViewModels;
using Erapkey.WinUI.Views;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using System.Runtime.InteropServices;
using Windows.Graphics;
using WinRT.Interop;

namespace Erapkey.WinUI;

/// <summary>
/// The window host: title bar, Mica, size and position from the settings, the theme, and which screen shows —
/// <see cref="UnlockView"/> or <see cref="ShellView"/>. Closing hides it to the tray once the vault was unlocked.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly IntPtr _handle;
    private RectInt32 _normalBounds;
    private bool _stateRestored;
    private bool _closed;

    public MainWindow(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        _handle = WindowNative.GetWindowHandle(this);

        Title = Constants.DisplayName;
        AppTitleBar.Title = Constants.DisplayName;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "pass-man.ico"));
        Dialogs = new DialogService(Root, BringToFront);

        PlaceWindow();
        AppWindow.Changed += AppWindow_Changed;
        AppWindow.Closing += AppWindow_Closing;
        Activated += (_, _) => RestoreState();
        Closed += (_, _) => _closed = true;
        ApplyTheme(settings.ThemeMode);
    }

    public DialogService Dialogs { get; }

    public IntPtr Handle => _handle;

    private OverlappedPresenter? Presenter => AppWindow.Presenter as OverlappedPresenter;

    /// <summary>Whether a dialog can show without bringing the window forward first.</summary>
    public bool CanShowDialog =>
        !_closed && AppWindow.IsVisible && Presenter?.State != OverlappedPresenterState.Minimized && !Dialogs.IsBusy;

    private UnlockView? Unlock => Body.Content as UnlockView;

    private ShellView? Shell => Body.Content as ShellView;

    public void ShowUnlock(UnlockViewModel viewModel)
    {
        Body.Content = new UnlockView(viewModel, _handle);
    }

    /// <summary>Shows the vault of this unlock; <paramref name="openSettings"/> after a language change.</summary>
    public void ShowShell(IServiceProvider services, bool openSettings = false)
    {
        // The pages still run on the mock-up's demo data; they move to the vault's services in the next stage.
        var main = new MainViewModel();
        main.Settings.Theme = _settings.ThemeMode;
        main.Settings.LanguageIndex = _settings.Language switch { "en" => 1, "ru" => 2, _ => 0 };
        App.Main = main;
        Body.Content = new ShellView(main, Dialogs, openSettings);
    }

    public void ShowStartupError(string message) => Unlock?.ShowStartupError(message);

    public void ResetUnlockForSessionLock() => Unlock?.ResetForSessionLock();

    public void SelectEntry(Guid entryId) => Shell?.SelectEntry(entryId);

    /// <summary>Offers Windows Hello on the unlock screen, once it is on screen.</summary>
    public void OfferWindowsHello()
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (Unlock is { } unlock && AppWindow.IsVisible)
                unlock.ViewModel.OfferWindowsHelloOnce();
        });
    }

    /// <summary>Restores, shows and activates the window, from the tray or behind other windows.</summary>
    public void BringToFront()
    {
        if (_closed)
            return;

        if (Presenter?.State == OverlappedPresenterState.Minimized)
            Presenter.Restore();
        AppWindow.Show();
        Activate();
        SetForegroundWindow(_handle);
        Unlock?.FocusPassword();
    }

    public void ApplyTheme(AppTheme theme)
    {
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

    public new void Close()
    {
        if (!_closed)
            base.Close();
    }

    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        // Before the first unlock closing leaves the application, as the WPF login window did.
        if (!App.Current.KeepsRunningInTray)
            return;

        args.Cancel = true;
        AppWindow.Hide();
    }

    private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if ((args.DidPositionChange || args.DidSizeChange) && Presenter?.State == OverlappedPresenterState.Restored)
            _normalBounds = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
    }

    private double Scale => GetDpiForWindow(_handle) / 96.0;

    /// <summary>
    /// The size and position saved by either client, in device-independent units as WPF stores them,
    /// if they are still on a screen; otherwise the WPF window's default size, centred.
    /// </summary>
    private void PlaceWindow()
    {
        var scale = Scale;
        int Px(double dips) => (int)Math.Round(dips * scale);
        if (Presenter is { } presenter)
        {
            presenter.PreferredMinimumWidth = Px(640);
            presenter.PreferredMinimumHeight = Px(360);
        }

        if (_settings.MainWindowSettings is { Width: > 0, Height: > 0 } saved)
        {
            var bounds = new RectInt32(Px(saved.Left), Px(saved.Top), Px(saved.Width), Px(saved.Height));
            if (DisplayArea.GetFromRect(bounds, DisplayAreaFallback.None) is not null)
            {
                AppWindow.MoveAndResize(bounds);
                _normalBounds = bounds;
                return;
            }
        }

        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = Math.Min(Px(1000), area.Width);
        var height = Math.Min(Px(660), area.Height);
        _normalBounds = new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
        AppWindow.MoveAndResize(_normalBounds);
    }

    /// <summary>Maximizes the window once it is first shown, if it was maximized when last saved.</summary>
    private void RestoreState()
    {
        if (_stateRestored)
            return;

        _stateRestored = true;
        if (_settings.MainWindowSettings?.WindowState == WindowPlacementState.Maximized)
            Presenter?.Maximize();
    }

    /// <summary>Writes the window's normal bounds and state into the settings; false when nothing changed or it is minimized.</summary>
    public bool CaptureState(AppSettings settings)
    {
        if (_closed || Presenter is not { } presenter || presenter.State == OverlappedPresenterState.Minimized
            || _normalBounds.Width <= 0 || _normalBounds.Height <= 0)
            return false;

        var scale = Scale;
        var current = new WindowSettings
        {
            Left = _normalBounds.X / scale,
            Top = _normalBounds.Y / scale,
            Width = _normalBounds.Width / scale,
            Height = _normalBounds.Height / scale,
            WindowState = presenter.State == OverlappedPresenterState.Maximized ? WindowPlacementState.Maximized : WindowPlacementState.Normal
        };
        if (current.Equals(settings.MainWindowSettings))
            return false;

        settings.MainWindowSettings = current;
        return true;
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr window);
}
