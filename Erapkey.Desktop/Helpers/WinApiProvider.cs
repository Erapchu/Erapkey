using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Erapkey.Desktop.Helpers
{
    /// <summary>Win32 for the tray icon and the windows.</summary>
    internal static class WinApiProvider
    {
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        private const uint GetOwner = 4; // GW_OWNER
        private const uint CloseMessage = 0x0010; // WM_CLOSE

        /// <summary>
        /// Asks the system dialogs of this thread owned by <paramref name="owner"/> (choosing a file, message boxes) to close.
        /// </summary>
        public static void CloseSystemDialogs(IntPtr owner)
        {
            EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
            {
                if (GetWindow(window, GetOwner) == owner && IsWindowVisible(window) && HwndSource.FromHwnd(window) == null)
                    PostMessage(window, CloseMessage, IntPtr.Zero, IntPtr.Zero);
                return true;
            }, IntPtr.Zero);
        }

        [return: MarshalAs(UnmanagedType.Bool)]
        private delegate bool WindowEnumerator(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumThreadWindows(uint threadId, WindowEnumerator callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr window, uint command);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll", EntryPoint = "PostMessageW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;

            public POINT(int x, int y)
            {
                X = x;
                Y = y;
            }
        }
    }
}
