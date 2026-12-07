using Erapkey.Core.Helpers;
using System;
using System.Threading;
using Erapkey.Windows.Browser;
using Erapkey.Windows.Interprocess;
using Velopack;

namespace Erapkey.Desktop
{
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

            // The named mutex marks the running instance. It must stay alive until the application ends:
            // once its handle is closed (Dispose or the finalizer), the next start considers itself the first.
            using var instanceMutex = new Mutex(true, Constants.SingleInstanceMutexName, out var isFirstInstance);
            if (!isFirstInstance)
            {
                // Bring the running instance forward and leave.
                RunningInstance.ShowMainWindow();
                return;
            }

            var app = new App();
            app.InitializeComponent();
            app.Run();
        }
    }
}
