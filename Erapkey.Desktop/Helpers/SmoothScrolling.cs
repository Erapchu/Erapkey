using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Erapkey.Desktop.Helpers
{
    /// <summary>
    /// Mouse-wheel scrolling that glides to where a notch takes it instead of jumping there. Set on a
    /// <see cref="ScrollViewer"/>, or on a control whose template holds one, such as a list; a
    /// virtualizing list also needs <c>VirtualizingPanel.ScrollUnit="Pixel"</c> to move by less than an item.
    /// </summary>
    /// <remarks>
    /// A notch goes as far as the stock wheel does. A precision touchpad's small deltas are smooth
    /// already and scroll at once, and so does everything when animations are off.
    /// </remarks>
    public static class SmoothScrolling
    {
        public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
            "IsEnabled", typeof(bool), typeof(SmoothScrolling), new PropertyMetadata(false, OnIsEnabledChanged));

        public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

        public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

        private static readonly ConditionalWeakTable<ScrollViewer, Glide> Glides = new();

        private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not UIElement element)
                return;

            element.PreviewMouseWheel -= OnPreviewMouseWheel;
            if (e.NewValue is true)
                element.PreviewMouseWheel += OnPreviewMouseWheel;
        }

        private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            // With a modifier the wheel zooms or goes sideways: the stock handling stays.
            if (e.Handled || Keyboard.Modifiers != ModifierKeys.None || sender is not DependencyObject host ||
                !UiAnimations.ShouldAnimate(host))
                return;

            var viewer = host as ScrollViewer ?? FindScrollViewer(host);
            if (viewer == null || viewer.ScrollableHeight <= 0 || IsInInnerScroller(e.OriginalSource as DependencyObject, viewer))
                return;

            if (Glides.GetValue(viewer, static v => new Glide(v)).Scroll(e.Delta))
                e.Handled = true;
        }

        private static ScrollViewer FindScrollViewer(DependencyObject parent)
        {
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                var child = VisualTreeHelper.GetChild(parent, index);
                if ((child as ScrollViewer ?? FindScrollViewer(child)) is { } viewer)
                    return viewer;
            }

            return null;
        }

        /// <summary>Whether the wheel is over a scroller inside <paramref name="viewer"/> that can scroll itself.</summary>
        private static bool IsInInnerScroller(DependencyObject source, ScrollViewer viewer)
        {
            for (var element = source; element != null && element != viewer;
                 element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
            {
                if (element is ScrollViewer { ScrollableHeight: > 0 })
                    return true;
            }

            return false;
        }

        private sealed class Glide
        {
            // The stock distance of a notch: WheelScrollLines lines of ScrollViewer's 16 px.
            private const double NotchDelta = Mouse.MouseWheelDeltaForOneLine;
            private const double LineHeight = 16;

            // What is left shrinks by e every 80 ms: 95% of a notch in 240 ms, at rest in about 370,
            // near the soft glide of the system's own wheel scrolling. Each notch adds to the speed
            // rather than restarting the glide, as inertia does, so a fast spin keeps one smooth motion.
            private const double TimeConstant = 0.08;

            private readonly ScrollViewer _viewer;
            private double _offset;
            private double _target;
            private TimeSpan _lastFrame;
            private bool _running;

            public Glide(ScrollViewer viewer)
            {
                _viewer = viewer;

                // A click (the scroll bar, a row) or a key catches the glide where it is.
                viewer.PreviewMouseDown += (_, _) => Stop();
                viewer.PreviewKeyDown += (_, _) => Stop();
            }

            /// <returns>False at an end the wheel pushes against, so that an outer scroller can have it.</returns>
            public bool Scroll(int delta)
            {
                if (!_running)
                    _offset = _target = _viewer.VerticalOffset;

                var notches = delta / NotchDelta;
                var lines = SystemParameters.WheelScrollLines;
                var distance = lines < 0
                    ? notches * _viewer.ViewportHeight // "One screen at a time"
                    : notches * lines * LineHeight;
                var target = Math.Clamp(_target - distance, 0, _viewer.ScrollableHeight);

                if (target == _target)
                    return _running;

                _target = target;

                // A precision touchpad reports many small deltas a frame: smoothing them would only lag.
                if (delta % NotchDelta != 0)
                {
                    Stop();
                    _offset = target;
                    _viewer.ScrollToVerticalOffset(target);
                    return true;
                }

                if (!_running)
                {
                    _running = true;
                    _lastFrame = TimeSpan.Zero;
                    CompositionTarget.Rendering += OnRendering;
                }

                return true;
            }

            private void Stop()
            {
                if (!_running)
                    return;

                _running = false;
                CompositionTarget.Rendering -= OnRendering;
            }

            private void OnRendering(object sender, EventArgs e)
            {
                if (!_viewer.IsVisible)
                {
                    Stop();
                    return;
                }

                // Rendering can be raised more than once for a frame.
                var now = ((RenderingEventArgs)e).RenderingTime;
                if (now == _lastFrame)
                    return;

                var elapsed = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Min((now - _lastFrame).TotalSeconds, 0.1);
                _lastFrame = now;

                // The extent may have changed under the glide.
                _target = Math.Clamp(_target, 0, _viewer.ScrollableHeight);
                _offset += (_target - _offset) * (1 - Math.Exp(-elapsed / TimeConstant));
                if (Math.Abs(_target - _offset) < 0.5)
                {
                    _offset = _target;
                    Stop();
                }

                // The window's layout rounding puts the content on whole device pixels.
                _viewer.ScrollToVerticalOffset(_offset);
            }
        }
    }
}
