using System;
using System.Runtime.InteropServices;

namespace Erapkey.Windows.Session
{
    /// <summary>
    /// The user's Windows session: how long there has been no input, and notifications about the session being locked.
    /// The UI hooks the messages of its own window and passes them to <see cref="IsLockMessage"/>.
    /// </summary>
    public static partial class WindowsSession
    {
        private const int SessionChangeMessage = 0x02B1; // WM_WTSSESSION_CHANGE
        private const int SessionLock = 0x7;              // WTS_SESSION_LOCK
        private const int NotifyForThisSession = 0;

        /// <summary>Time since the last keyboard or mouse input in this session; null when Windows does not tell.</summary>
        public static TimeSpan? GetIdleTime()
        {
            var input = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref input))
                return null;

            // LASTINPUTINFO uses the Win32 tick count. On .NET 11, Environment.TickCount excludes time spent asleep.
            return TimeSpan.FromMilliseconds(unchecked(GetTickCount() - input.Tick));
        }

        /// <summary>
        /// Asks Windows to send session changes to <paramref name="window"/>. Returns false on failure;
        /// <see cref="Marshal.GetLastPInvokeError"/> then tells why.
        /// </summary>
        public static bool RegisterSessionNotification(IntPtr window) =>
            WTSRegisterSessionNotification(window, NotifyForThisSession);

        public static void UnregisterSessionNotification(IntPtr window) =>
            WTSUnRegisterSessionNotification(window);

        /// <summary>Whether a window message says that the session was locked (Win+L, the lock screen).</summary>
        public static bool IsLockMessage(int message, IntPtr wParam) =>
            message == SessionChangeMessage && wParam.ToInt64() == SessionLock;

        [StructLayout(LayoutKind.Sequential)]
        private struct LastInputInfo
        {
            internal uint Size;
            internal uint Tick;
        }

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetLastInputInfo(ref LastInputInfo input);

        [LibraryImport("kernel32.dll")]
        private static partial uint GetTickCount();

        [LibraryImport("wtsapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool WTSRegisterSessionNotification(IntPtr hwnd, uint flags);

        [LibraryImport("wtsapi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool WTSUnRegisterSessionNotification(IntPtr hwnd);
    }
}
