using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Erapkey.WinUI.Helpers;

/// <summary>
/// Puts the right cursor back when a WinUI popup window opens under a still pointer.
/// </summary>
/// <remarks>
/// Menus, flyouts, drop-downs and tooltips are top-level windows of their own. When one appears under the pointer,
/// Windows asks it for a cursor before its content is ready, nobody answers, and the pointer keeps the last cursor
/// Windows drew itself: a window edge's resize arrow, or the busy cursor after a start or a return from the tray.
/// It stays until the mouse moves (microsoft-ui-xaml #8829). Unigram works around it the same way.
///
/// One out-of-context WinEvent hook on the UI thread sees every popup window of this thread being shown, and sets the
/// cursor the pointer should have: the arrow over a popup, otherwise what WinUI last set for the main window. On the
/// next move WinUI takes over again.
/// </remarks>
internal static unsafe partial class PopupCursor
{
    private const string PopupWindowClass = "Microsoft.UI.Content.PopupWindowSiteBridge";

    private const uint EVENT_OBJECT_SHOW = 0x8002;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const int OBJID_WINDOW = 0;
    private const int CHILDID_SELF = 0;
    private const uint GA_ROOT = 2;

    // Set once on the UI thread and kept for the life of the process: the hook belongs to that thread.
    private static IntPtr _hook;
    private static Func<Window?>? _mainWindow;

    /// <summary>Starts watching popups of the calling (UI) thread. Returns false if Windows refused the hook.</summary>
    public static bool Install(Func<Window?> mainWindow)
    {
        if (_hook != IntPtr.Zero)
            return true;

        _mainWindow = mainWindow;
        // Out of context: nothing is injected, and the callback is posted to this thread's queue, so it runs on the
        // UI thread between messages.
        _hook = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, IntPtr.Zero, &OnObjectShown,
            (uint)Environment.ProcessId, GetCurrentThreadId(), WINEVENT_OUTOFCONTEXT);
        return _hook != IntPtr.Zero;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnObjectShown(IntPtr hook, uint eventType, IntPtr window, int objectId, int childId, uint thread, uint time)
    {
        // Nothing may be thrown back into user32; a wrong cursor until the next move is all that is at stake.
        try
        {
            if (objectId == OBJID_WINDOW && childId == CHILDID_SELF && IsPopupWindow(window))
                RestoreCursor();
        }
        catch
        {
        }
    }

    private static void RestoreCursor()
    {
        if (!GetCursorPos(out var point))
            return;
        var under = GetAncestor(WindowFromPoint(point), GA_ROOT);
        if (under == IntPtr.Zero)
            return;

        // Over a popup (the one just shown, or a menu beside its submenu) it is the arrow, as popup content shows.
        // Over the main window it is what WinUI last asked for there, so a tooltip over a link leaves the hand.
        var cursor = IsPopupWindow(under) ? SystemCursor(IDC.Arrow) : MainWindowCursor(under);
        if (cursor != IntPtr.Zero)
            SetCursor(cursor);
    }

    private static IntPtr MainWindowCursor(IntPtr window)
    {
        if (_mainWindow?.Invoke() is not { } main || Microsoft.UI.Win32Interop.GetWindowFromWindowId(main.AppWindow.Id) != window)
            return IntPtr.Zero;
        if (main.Content?.XamlRoot?.ContentIsland is not { } island)
            return IntPtr.Zero;

        // The input source WinUI itself sets the cursor on: one per island.
        var shape = InputPointerSource.GetForIsland(island).Cursor is InputSystemCursor system ? system.CursorShape : InputSystemCursorShape.Arrow;
        return SystemCursor(shape switch
        {
            InputSystemCursorShape.Hand => IDC.Hand,
            InputSystemCursorShape.IBeam => IDC.IBeam,
            InputSystemCursorShape.SizeWestEast => IDC.SizeWE,
            InputSystemCursorShape.SizeNorthSouth => IDC.SizeNS,
            InputSystemCursorShape.SizeNorthwestSoutheast => IDC.SizeNWSE,
            InputSystemCursorShape.SizeNortheastSouthwest => IDC.SizeNESW,
            InputSystemCursorShape.SizeAll => IDC.SizeAll,
            InputSystemCursorShape.Cross => IDC.Cross,
            InputSystemCursorShape.Wait => IDC.Wait,
            InputSystemCursorShape.AppStarting => IDC.AppStarting,
            InputSystemCursorShape.UniversalNo => IDC.No,
            InputSystemCursorShape.Help => IDC.Help,
            _ => IDC.Arrow,
        });
    }

    private static bool IsPopupWindow(IntPtr window)
    {
        // Longer than the name (42): GetClassName truncates, and a longer name starting the same must not match.
        const int Length = 46;
        var buffer = stackalloc char[Length];
        var count = GetClassNameW(window, buffer, Length);
        return count == PopupWindowClass.Length && new ReadOnlySpan<char>(buffer, count).SequenceEqual(PopupWindowClass);
    }

    // System cursors are shared: LoadCursor returns the same handle each time, and it is never destroyed.
    private static IntPtr SystemCursor(IDC id) => LoadCursorW(IntPtr.Zero, (IntPtr)(int)id);

    private enum IDC
    {
        Arrow = 32512, IBeam = 32513, Wait = 32514, Cross = 32515, SizeNWSE = 32642, SizeNESW = 32643,
        SizeWE = 32644, SizeNS = 32645, SizeAll = 32646, No = 32648, Hand = 32649, AppStarting = 32650, Help = 32651,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module,
        delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int, int, uint, uint, void> callback, uint processId, uint threadId, uint flags);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out POINT point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr WindowFromPoint(POINT point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetAncestor(IntPtr window, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int GetClassNameW(IntPtr window, char* name, int length);

    [LibraryImport("user32.dll")]
    private static partial IntPtr LoadCursorW(IntPtr instance, IntPtr name);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetCursor(IntPtr cursor);
}
