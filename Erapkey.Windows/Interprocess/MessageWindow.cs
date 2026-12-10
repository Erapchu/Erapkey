using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Erapkey.Windows.Interprocess
{
    /// <summary>A window message: return true when handled.</summary>
    public delegate bool WindowMessageHandler(int message, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// A hidden top-level window that never shows, for UIs without one of their own that lives as long as the application:
    /// the notification area icon, session notifications and <see cref="RunningInstance"/> messages go to it.
    /// It is not a message-only window, because those receive neither broadcasts (TaskbarCreated) nor
    /// <see cref="RunningInstance"/> lookups. Create and use it on one UI thread.
    /// </summary>
    public sealed unsafe partial class MessageWindow : IDisposable
    {
        private const uint PopupStyle = 0x80000000;  // WS_POPUP
        private const uint ToolWindowStyle = 0x80;   // WS_EX_TOOLWINDOW: never in the taskbar or Alt+Tab

        private static readonly Dictionary<IntPtr, MessageWindow> Windows = [];
        private static ushort _classAtom;

        /// <summary>Raised for each message of the window.</summary>
        public event WindowMessageHandler MessageReceived;

        public IntPtr Handle { get; private set; }

        public MessageWindow(string title)
        {
            var instance = GetModuleHandle(null);
            if (_classAtom == 0)
            {
                fixed (char* className = "Erapkey.MessageWindow")
                {
                    var windowClass = new WindowClass
                    {
                        Size = (uint)sizeof(WindowClass),
                        WindowProcedure = &WindowProcedure,
                        Instance = instance,
                        ClassName = className
                    };
                    _classAtom = RegisterClassEx(&windowClass);
                    if (_classAtom == 0)
                        throw new Win32Exception(Marshal.GetLastPInvokeError());
                }
            }

            Handle = CreateWindowEx(ToolWindowStyle, (IntPtr)_classAtom, title, PopupStyle, 0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            if (Handle == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            Windows[Handle] = this;
        }

        [UnmanagedCallersOnly]
        private static IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (Windows.TryGetValue(window, out var owner) && owner.MessageReceived is { } handlers)
                {
                    foreach (WindowMessageHandler handler in handlers.GetInvocationList())
                    {
                        if (handler((int)message, wParam, lParam))
                            return IntPtr.Zero;
                    }
                }
            }
            catch (Exception ex)
            {
                // An exception must not cross into native code.
                System.Diagnostics.Trace.TraceError("Window message {0} failed: {1}", message, ex);
            }
            return DefWindowProc(window, message, wParam, lParam);
        }

        public void Dispose()
        {
            if (Handle == IntPtr.Zero)
                return;

            Windows.Remove(Handle);
            DestroyWindow(Handle);
            Handle = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowClass
        {
            public uint Size;
            public uint Style;
            public delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr> WindowProcedure;
            public int ClassExtra;
            public int WindowExtra;
            public IntPtr Instance;
            public IntPtr Icon;
            public IntPtr Cursor;
            public IntPtr Background;
            public char* MenuName;
            public char* ClassName;
            public IntPtr SmallIcon;
        }

        [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
        private static partial IntPtr GetModuleHandle(string moduleName);

        [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)]
        private static partial ushort RegisterClassEx(WindowClass* windowClass);

        [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        private static partial IntPtr CreateWindowEx(uint extendedStyle, IntPtr className, string windowName, uint style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

        [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")]
        private static partial IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool DestroyWindow(IntPtr window);
    }
}
