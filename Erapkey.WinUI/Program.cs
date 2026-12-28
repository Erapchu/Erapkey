using Erapkey.Core.Helpers;
using Erapkey.Windows.Browser;
using Erapkey.Windows.Interprocess;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Velopack;

namespace Erapkey.WinUI;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Must run first: handles install/uninstall/update hooks (and exits for them)
        // and applies an update downloaded during the previous session.
        VelopackApp.Build()
            // Browsers must not keep starting a host that is gone.
            .OnBeforeUninstallFastCallback(_ => NativeMessagingRegistration.Unregister())
            .Run();

        // The named mutex marks the running instance (WPF or WinUI) and must live until the application ends.
        using var instanceMutex = new Mutex(true, Constants.SingleInstanceMutexName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            // Bring the running instance forward and leave.
            RunningInstance.ShowMainWindow();
            return;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
    }
}
