using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        global::WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(initialization =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new PreviewApp(args);
        });
    }
}

internal sealed class PreviewApp : Application
{
    private readonly string[] _args;
    private ShellWindow? _window;

    public PreviewApp(string[] args)
    {
        _args = args;
        Resources.MergedDictionaries.Add(new XamlControlsResources());
        if (args.Contains("--light")) RequestedTheme = ApplicationTheme.Light;
        if (args.Contains("--dark")) RequestedTheme = ApplicationTheme.Dark;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new ShellWindow(_args);
        _window.Activate();
    }
}
