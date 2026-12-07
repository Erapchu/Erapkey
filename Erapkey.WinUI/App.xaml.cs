using Microsoft.UI.Xaml;

namespace Erapkey.WinUI;

public sealed partial class App : Application
{
    private readonly string[] _args = Environment.GetCommandLineArgs().Skip(1).ToArray();
    private ShellWindow? _window;

    public App()
    {
        UnhandledException += (_, e) => TracePreviewFailure(e.Exception);
        try
        {
            if (_args.Contains("--light")) RequestedTheme = ApplicationTheme.Light;
            if (_args.Contains("--dark")) RequestedTheme = ApplicationTheme.Dark;
            InitializeComponent();
        }
        catch (Exception exception)
        {
            TracePreviewFailure(exception);
            throw;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _window = new ShellWindow(_args);
            _window.Activate();
        }
        catch (Exception exception)
        {
            TracePreviewFailure(exception);
            throw;
        }
    }

    private void TracePreviewFailure(Exception exception)
    {
        // Only the synthetic CI preview can opt into logging an exception.
        if (!_args.Contains("--preview") ||
            Environment.GetEnvironmentVariable("ERAPKEY_PREVIEW_FAILURE_LOG") is not { Length: > 0 } file) return;
        try { File.AppendAllText(file, exception + Environment.NewLine); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
