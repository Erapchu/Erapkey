using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Erapkey.Windows.Interprocess
{
    /// <summary>
    /// The icon in the notification area, on a <see cref="MessageWindow"/>: a click (or Enter) calls <c>select</c>,
    /// the context menu (right click, Shift+F10) lists the given commands. The icon comes back after Explorer restarts.
    /// </summary>
    public sealed unsafe partial class NotifyIcon : IDisposable
    {
        private const int CallbackMessage = 0x8001; // WM_APP + 1
        private const int ContextMenuNotification = 0x007B;
        private const int LeftButtonUp = 0x0202;
        private const int RightButtonUp = 0x0205;
        private const int Select = 0x0400;
        private const int KeySelect = 0x0401;

        private const uint Add = 0;
        private const uint Delete = 2;
        private const uint SetFocus = 3;
        private const uint SetVersion = 4;
        private const uint Version4 = 4;
        private const uint MessageFlag = 0x01;
        private const uint IconFlag = 0x02;
        private const uint TipFlag = 0x04;
        private const uint ShowTipFlag = 0x80;

        private const uint StringItem = 0x0;          // MF_STRING
        private const uint ReturnCommand = 0x0100;    // TPM_RETURNCMD
        private const uint RightButton = 0x0002;      // TPM_RIGHTBUTTON
        private const uint NoNotify = 0x0080;         // TPM_NONOTIFY
        private const uint NullMessage = 0;           // WM_NULL

        private readonly MessageWindow _window;
        private readonly Action _select;
        private readonly Func<IReadOnlyList<(string Text, Action Run)>> _menu;
        private readonly uint _taskbarCreated;
        private NotifyIconData _data;
        private bool _version4;
        private bool _disposed;

        /// <param name="icon">An HICON the caller owns, see <see cref="LoadSmallIcon"/>.</param>
        /// <param name="menu">The commands of the context menu, read each time it opens (texts may change language).</param>
        public NotifyIcon(MessageWindow window, IntPtr icon, string tip, Action select,
            Func<IReadOnlyList<(string Text, Action Run)>> menu)
        {
            _window = window;
            _select = select;
            _menu = menu;
            _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            _data = new NotifyIconData
            {
                Size = (uint)sizeof(NotifyIconData),
                Window = window.Handle,
                Id = 1,
                Flags = MessageFlag | IconFlag | TipFlag | ShowTipFlag,
                CallbackMessage = CallbackMessage,
                Icon = icon,
                Version = Version4
            };
            var length = Math.Min(tip.Length, 127);
            fixed (char* destination = _data.Tip)
                tip.AsSpan(0, length).CopyTo(new Span<char>(destination, 128));

            window.MessageReceived += OnMessage;
            Register();
        }

        /// <summary>Loads the small (notification area) size of an .ico file; free it with <see cref="DestroyIcon"/>.</summary>
        public static IntPtr LoadSmallIcon(string path) =>
            LoadImage(IntPtr.Zero, path, 1 /* IMAGE_ICON */, GetSystemMetrics(49), GetSystemMetrics(50), 0x10 /* LR_LOADFROMFILE */);

        public static void DestroyIcon(IntPtr icon)
        {
            if (icon != IntPtr.Zero)
                DestroyIconNative(icon);
        }

        private void Register()
        {
            if (!ShellNotifyIcon(Add, ref _data))
            {
                System.Diagnostics.Trace.TraceWarning("Could not add the notification area icon.");
                return;
            }

            _version4 = ShellNotifyIcon(SetVersion, ref _data);
        }

        private bool OnMessage(int message, IntPtr wParam, IntPtr lParam)
        {
            if (message == _taskbarCreated && _taskbarCreated != 0)
            {
                Register();
                return false;
            }

            if (message != CallbackMessage)
                return false;

            // Version 4 puts the notification in the low word of lParam.
            var notification = unchecked((ushort)lParam.ToInt64());
            if (_version4)
            {
                if (notification is Select or KeySelect)
                    _select();
                else if (notification == ContextMenuNotification)
                    ShowMenu(wParam);
            }
            else if (notification == LeftButtonUp)
            {
                _select();
            }
            else if (notification == RightButtonUp && GetCursorPos(out var cursor))
            {
                ShowMenu((IntPtr)((cursor.Y << 16) | (cursor.X & 0xFFFF)));
            }

            return true;
        }

        private void ShowMenu(IntPtr packedPosition)
        {
            var packed = packedPosition.ToInt64();
            var point = new Point { X = unchecked((short)packed), Y = unchecked((short)(packed >> 16)) };
            var byKeyboard = point.X == -1 && point.Y == -1;
            if (byKeyboard)
            {
                var icon = new NotifyIconIdentifier { Size = (uint)sizeof(NotifyIconIdentifier), Window = _data.Window, Id = _data.Id };
                if (ShellNotifyIconGetRect(ref icon, out var bounds) == 0)
                    point = new Point { X = (bounds.Left + bounds.Right) / 2, Y = (bounds.Top + bounds.Bottom) / 2 };
                else
                    GetCursorPos(out point);
            }

            var commands = _menu();
            var menu = CreatePopupMenu();
            try
            {
                for (var index = 0; index < commands.Count; index++)
                    AppendMenu(menu, StringItem, (UIntPtr)(index + 1), commands[index].Text);

                // Without this the menu does not close when the user clicks elsewhere.
                SetForegroundWindow(_window.Handle);
                var chosen = TrackPopupMenuEx(menu, ReturnCommand | RightButton | NoNotify, point.X, point.Y, _window.Handle, IntPtr.Zero);
                PostMessage(_window.Handle, NullMessage, IntPtr.Zero, IntPtr.Zero);
                if (chosen > 0 && chosen <= commands.Count)
                    commands[chosen - 1].Run();
                else if (byKeyboard && !_disposed)
                    ShellNotifyIcon(SetFocus, ref _data);
            }
            finally
            {
                DestroyMenu(menu);
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _window.MessageReceived -= OnMessage;
            ShellNotifyIcon(Delete, ref _data);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NotifyIconData
        {
            public uint Size;
            public IntPtr Window;
            public uint Id;
            public uint Flags;
            public uint CallbackMessage;
            public IntPtr Icon;
            public fixed char Tip[128];
            public uint State;
            public uint StateMask;
            public fixed char Info[256];
            public uint Version;
            public fixed char InfoTitle[64];
            public uint InfoFlags;
            public Guid Guid;
            public IntPtr BalloonIcon;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NotifyIconIdentifier
        {
            public uint Size;
            public IntPtr Window;
            public uint Id;
            public Guid Guid;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool ShellNotifyIcon(uint message, ref NotifyIconData data);

        [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconGetRect")]
        private static partial int ShellNotifyIconGetRect(ref NotifyIconIdentifier identifier, out Rect bounds);

        [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
        private static partial uint RegisterWindowMessage(string message);

        [LibraryImport("user32.dll")]
        private static partial int GetSystemMetrics(int index);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetCursorPos(out Point point);

        [LibraryImport("user32.dll")]
        private static partial IntPtr CreatePopupMenu();

        [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string text);

        [LibraryImport("user32.dll")]
        private static partial int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr parameters);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool DestroyMenu(IntPtr menu);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetForegroundWindow(IntPtr window);

        [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [LibraryImport("user32.dll", EntryPoint = "LoadImageW", StringMarshalling = StringMarshalling.Utf16)]
        private static partial IntPtr LoadImage(IntPtr instance, string name, uint type, int width, int height, uint flags);

        [LibraryImport("user32.dll", EntryPoint = "DestroyIcon")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool DestroyIconNative(IntPtr icon);
    }
}
