using Erapkey.Core.Localization;
using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml;

namespace Erapkey.WinUI;

/// <summary>
/// Mock-up of the Erapkey desktop window in WinUI 3, on demo data. Switches:
/// <c>--light</c>/<c>--dark</c>, <c>--page=trash|settings|appearance|security|sync|about</c>,
/// <c>--category=logins|sshkeys|cards|hosts</c>, <c>--select=name</c>, <c>--edit</c>, <c>--new</c> and <c>--dialog=group</c>.
/// </summary>
public sealed partial class App : Application
{
    private readonly string[] _args = Environment.GetCommandLineArgs().Skip(1).ToArray();
    private MainWindow? _window;

    public App()
    {
        UnhandledException += (_, e) => TracePreviewFailure(e.Exception);
        try
        {
            InitializeComponent();
        }
        catch (Exception exception)
        {
            TracePreviewFailure(exception);
            throw;
        }
    }

    /// <summary>The view model of the open window, for its pages.</summary>
    public static MainViewModel Main { get; private set; } = null!;

    public static new App Current => (App)Application.Current;

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var settings = new StartupOptions(_args);
            Open(settings);
        }
        catch (Exception exception)
        {
            TracePreviewFailure(exception);
            throw;
        }
    }

    /// <summary>
    /// Strings are read when pages load, so a language change opens the window again on the same page.
    /// </summary>
    public void ChangeLanguage(int languageIndex, AppTheme theme)
    {
        LocalizationManager.Instance.Apply(languageIndex switch { 1 => "en", 2 => "ru", _ => "system" });
        var old = _window;
        Open(new StartupOptions([]) { Page = "settings", Theme = theme, LanguageIndex = languageIndex });
        old?.Close();
    }

    private void Open(StartupOptions options)
    {
        Main = new MainViewModel();
        Main.Settings.Theme = options.Theme;
        Main.Settings.LanguageIndex = options.LanguageIndex;
        _window = new MainWindow(Main, options);
        _window.Activate();
    }

    private void TracePreviewFailure(Exception exception)
    {
        // Only the CI capture opts into logging an exception.
        if (Environment.GetEnvironmentVariable("ERAPKEY_PREVIEW_FAILURE_LOG") is not { Length: > 0 } file) return;
        try { File.AppendAllText(file, exception + Environment.NewLine); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

public sealed class StartupOptions
{
    public StartupOptions(string[] args)
    {
        Theme = args.Contains("--light") ? AppTheme.Light : args.Contains("--dark") ? AppTheme.Dark : AppTheme.Inherit;
        Page = Value(args, "--page");
        Category = Value(args, "--category");
        Select = Value(args, "--select");
        Dialog = Value(args, "--dialog");
        Edit = args.Contains("--edit");
        New = args.Contains("--new");
    }

    public AppTheme Theme { get; init; }
    public int LanguageIndex { get; init; }
    public string? Page { get; init; }
    public string? Category { get; init; }
    public string? Select { get; init; }
    public string? Dialog { get; init; }
    public bool Edit { get; init; }
    public bool New { get; init; }

    private static string? Value(string[] args, string name) =>
        args.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..];
}
