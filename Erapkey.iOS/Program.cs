using Foundation;
using UIKit;

namespace Erapkey.iOS;

internal static class Program
{
    static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));
}

[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate { }

[Register("ErapkeySceneDelegate")]
public sealed class SceneDelegate : UIWindowSceneDelegate
{
    private UIWindow? _window;
    private VaultUi? _ui;
    private UIView? _cover;

    public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is not UIWindowScene windowScene) return;
        _window = new UIWindow(windowScene);
        _ui = new VaultUi(_window);
        _window.MakeKeyAndVisible();
    }

    public override void WillResignActive(UIScene scene)
    {
        if (_window is null || _cover is not null) return;
        _cover = new UIView(_window.Bounds)
        {
            BackgroundColor = UIColor.SystemGroupedBackground,
            AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
        };
        _window.AddSubview(_cover);
    }

    public override void DidEnterBackground(UIScene scene) => _ui?.Lock();

    public override void DidBecomeActive(UIScene scene)
    {
        _cover?.RemoveFromSuperview();
        _cover?.Dispose();
        _cover = null;
    }

    public override void DidDisconnect(UIScene scene) => _ui?.Lock();
}
