using Erapkey.Desktop.Settings;
using Erapkey.Windows.Session;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Erapkey.Desktop.Helpers
{
    /// <summary>
    /// Locks the vault when Windows locks the session or after the idle time set in Settings.
    /// The Windows side is <see cref="WindowsSession"/>; this class hooks the messages of a WPF window.
    /// </summary>
    internal sealed class VaultAutoLock : IDisposable
    {
        private readonly HwndSource _source;
        private readonly AppSettings _settings;
        private readonly Action _lockVault;
        private readonly DispatcherTimer _timer;
        private readonly bool _registered;
        private bool _idle;

        internal VaultAutoLock(HwndSource source, AppSettings settings, Action lockVault)
        {
            _source = source;
            _settings = settings;
            _lockVault = lockVault;
            source.AddHook(WindowProc);
            _registered = WindowsSession.RegisterSessionNotification(source.Handle);
            if (!_registered)
                Trace.TraceError("Could not register for Windows session notifications: {0}", Marshal.GetLastPInvokeError());

            _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += CheckIdle;
            _timer.Start();
        }

        private void CheckIdle(object sender, EventArgs e)
        {
            var idleLockTimeout = _settings.IdleLockTimeout;
            if (idleLockTimeout == IdleLockTimeout.Disabled)
            {
                _idle = false;
                return;
            }

            if (WindowsSession.GetIdleTime() is not { } idleTime)
                return;

            var idle = idleTime >= TimeSpan.FromMinutes((int)idleLockTimeout);
            var expired = idle && !_idle;
            _idle = idle;
            if (expired)
                _lockVault();
        }

        private IntPtr WindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (WindowsSession.IsLockMessage(message, wParam) && _settings.LockOnWindowsLock)
                _source.Dispatcher.InvokeAsync(_lockVault, DispatcherPriority.Send);

            return IntPtr.Zero;
        }

        public void Dispose()
        {
            _timer.Stop();
            _timer.Tick -= CheckIdle;
            if (_registered)
                WindowsSession.UnregisterSessionNotification(_source.Handle);
            _source.RemoveHook(WindowProc);
        }
    }
}
