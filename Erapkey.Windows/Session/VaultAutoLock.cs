using Erapkey.Core.Settings;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Erapkey.Windows.Session
{
    /// <summary>
    /// Locks the vault when Windows locks the session or after the idle time set in Settings.
    /// Create it on the UI thread: the lock runs there, through the <see cref="SynchronizationContext"/> of that thread.
    /// The UI passes the messages of <c>window</c> to <see cref="OnWindowMessage"/>.
    /// </summary>
    public sealed class VaultAutoLock : IDisposable
    {
        private readonly IntPtr _window;
        private readonly AppSettings _settings;
        private readonly Action _lockVault;
        private readonly SynchronizationContext _ui;
        private readonly Timer _timer;
        private readonly bool _registered;
        private bool _idle;

        public VaultAutoLock(IntPtr window, AppSettings settings, Action lockVault)
        {
            _window = window;
            _settings = settings;
            _lockVault = lockVault;
            _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Create VaultAutoLock on the UI thread.");
            _registered = WindowsSession.RegisterSessionNotification(window);
            if (!_registered)
                Trace.TraceError("Could not register for Windows session notifications: {0}", Marshal.GetLastPInvokeError());

            _timer = new Timer(_ => _ui.Post(_ => CheckIdle(), null), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }

        private void CheckIdle()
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

        /// <summary>Call for every message of the window given to the constructor.</summary>
        public void OnWindowMessage(int message, IntPtr wParam)
        {
            // Not inside the window procedure: locking closes windows.
            if (WindowsSession.IsLockMessage(message, wParam) && _settings.LockOnWindowsLock)
                _ui.Post(_ => _lockVault(), null);
        }

        public void Dispose()
        {
            _timer.Dispose();
            if (_registered)
                WindowsSession.UnregisterSessionNotification(_window);
        }
    }
}
