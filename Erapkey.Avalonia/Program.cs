using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
#if HEADLESS_SMOKE
using Avalonia.Headless;
using Avalonia.Media;
#endif

namespace Erapkey.AvaloniaClient;

internal static class Program
{
    internal static string? Screenshots { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        var builder = AppBuilder.Configure<ClientApp>();
#if HEADLESS_SMOKE
        if (args is not ["--smoke"] and not ["--smoke", _]) return 2;
        Screenshots = args.Length == 2 ? args[1] : null;
        builder = builder.UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont().With(new FontManagerOptions { DefaultFamilyName = "avares://Avalonia.Fonts.Inter/Assets#Inter" });
#else
        if (args.Length != 0) return 2;
        using var instance = new Mutex(initiallyOwned: true, "Erapkey.Avalonia.Preview.v1", out var first);
        if (!first) return 0;
        builder = builder.UsePlatformDetect();
#endif
        return builder.StartWithClassicDesktopLifetime(args);
    }
}

public sealed class ClientApp : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
#if HEADLESS_SMOKE
            RequestedThemeVariant = ThemeVariant.Light;
            var scratch = Directory.CreateTempSubdirectory("erapkey-av-test-");
            var window = new ShellWindow(scratch.FullName);
            window.Opened += async (_, _) => await window.RunSmokeAsync(scratch, desktop, Program.Screenshots);
            desktop.MainWindow = window;
#else
            desktop.MainWindow = new ShellWindow();
#endif
        }
        base.OnFrameworkInitializationCompleted();
    }
}
