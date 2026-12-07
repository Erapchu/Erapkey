using Erapkey.Core.Helpers;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Erapkey.Windows.Interprocess
{
    /// <summary>
    /// Lets a second start of the application bring the running instance forward. The running instance keeps a hidden
    /// window titled <see cref="Constants.InterprocessWindowName"/> and shows the vault when that window receives
    /// <see cref="ShowMainWindowMessage"/>.
    /// </summary>
    public static unsafe partial class RunningInstance
    {
        /// <summary>WM_USER + 1.</summary>
        public const int ShowMainWindowMessage = 0x0400 + 1;

        private const int MaxTitleLength = 260;

        /// <summary>Posts <see cref="ShowMainWindowMessage"/> to the hidden window of the running instance; false when there is none.</summary>
        public static bool ShowMainWindow()
        {
            var currentProcessId = Environment.ProcessId;
            // A Debug and a Release instance can run side by side; the window title tells them apart.
            foreach (var process in Process.GetProcessesByName(Constants.ProcessName))
            {
                using (process)
                {
                    if (process.Id == currentProcessId)
                        continue;

                    foreach (var window in GetThreadWindows(process))
                    {
                        if (GetWindowTitle(window) == Constants.InterprocessWindowName)
                            return PostMessage(window, ShowMainWindowMessage, IntPtr.Zero, IntPtr.Zero);
                    }
                }
            }
            return false;
        }

        private static List<IntPtr> GetThreadWindows(Process process)
        {
            var windows = new List<IntPtr>();
            var handle = GCHandle.Alloc(windows);
            try
            {
                foreach (ProcessThread thread in process.Threads)
                    EnumThreadWindows(thread.Id, &AddWindow, GCHandle.ToIntPtr(handle));
            }
            finally
            {
                handle.Free();
            }
            return windows;
        }

        [UnmanagedCallersOnly]
        private static int AddWindow(IntPtr window, IntPtr windows)
        {
            ((List<IntPtr>)GCHandle.FromIntPtr(windows).Target).Add(window);
            return 1; // continue
        }

        private static string GetWindowTitle(IntPtr window)
        {
            var title = stackalloc char[MaxTitleLength];
            var length = GetWindowText(window, title, MaxTitleLength);
            return new string(title, 0, Math.Max(length, 0));
        }

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool EnumThreadWindows(int threadId, delegate* unmanaged<IntPtr, IntPtr, int> callback, IntPtr lParam);

        [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")]
        private static partial int GetWindowText(IntPtr window, char* text, int maxCount);

        [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    }
}
