using System;
using System.Diagnostics;

namespace Erapkey.App.Settings
{
    [DebuggerDisplay("Left: {Left}, Top: {Top}, Width: {Width}, Height: {Height}, State: {WindowState}")]
    public class WindowSettings
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public SavedWindowState WindowState { get; set; }

        public override bool Equals(object obj)
        {
            return obj is WindowSettings settings &&
                   Left == settings.Left &&
                   Top == settings.Top &&
                   Width == settings.Width &&
                   Height == settings.Height &&
                   WindowState == settings.WindowState;
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Left, Top, Width, Height, WindowState);
        }
    }

    /// <summary>
    /// Window state in settings.json, written as a number: the values are those of WPF's and Avalonia's
    /// <c>WindowState</c>, so a cast converts either way.
    /// </summary>
    public enum SavedWindowState
    {
        Normal = 0,
        Minimized = 1,
        Maximized = 2,
    }
}
