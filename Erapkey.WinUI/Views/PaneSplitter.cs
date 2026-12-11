using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using System.Runtime.CompilerServices;
using VirtualKey = Windows.System.VirtualKey;

namespace Erapkey.WinUI.Views;

/// <summary>
/// A vertical bar in a grid column of its own that shares the width between the star columns on either side:
/// dragged with the mouse, or moved by the arrow keys when it has focus.
/// </summary>
/// <remarks>
/// A drag works the way Unigram's list/chat grip does: only the bar moves under the pointer, drawn as an accent line,
/// and the columns take the new widths when the button is released. Resizing the columns on every move laid the
/// page out again under the pointer, and the cursor flickered between the arrows and whatever was below. For the
/// drag the grid shows the arrows too, so the cursor holds wherever the bar is.
///
/// <para>
/// In place of the toolkit's GridSplitter, which crashes in a Native AOT build: it unboxes the column width read back
/// from <see cref="ColumnDefinition.WidthProperty"/>, and that cast fails under AOT (CommunityToolkit/Windows #612,
/// still in 8.3.261208). Here the widths come from <see cref="ColumnDefinition.ActualWidth"/> and are only written.
/// </para>
/// </remarks>
public sealed partial class PaneSplitter : UserControl
{
    private const double KeyStep = 16;
    private static readonly InputCursor SizeCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);

    private readonly Rectangle _line;
    private readonly TranslateTransform _offset = new();
    private double _startX;
    private double _startLeft;
    private double _startRight;
    private bool _dragging;
    private bool _pointerOver;
    private Grid? _cursorHost;
    private InputCursor? _hostCursor;

    public PaneSplitter()
    {
        _line = new Rectangle
        {
            Width = 3,
            RadiusX = 1.5,
            RadiusY = 1.5,
            Margin = new Thickness(0, 8, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Center,
            Opacity = 0,
        };
        Content = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { _line } };
        RenderTransform = _offset;
        // Drawn over the details while it is dragged across them.
        Canvas.SetZIndex(this, 1);
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        ProtectedCursor = SizeCursor;
        ActualThemeChanged += (_, _) => UpdateLine();
        Unloaded += (_, _) => EndDrag(apply: false);
    }

    /// <summary>A drag or a key press changed the widths: the moment to save them.</summary>
    public event EventHandler? Resized;

    // A plain UserControl has no automation element: a thumb lets screen readers and UI tests find the bar.
    protected override AutomationPeer OnCreateAutomationPeer() => new PaneSplitterAutomationPeer(this);

    private sealed partial class PaneSplitterAutomationPeer(PaneSplitter owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(PaneSplitter);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Thumb;
        protected override bool IsControlElementCore() => true;
    }

    protected override void OnPointerEntered(PointerRoutedEventArgs e)
    {
        base.OnPointerEntered(e);
        _pointerOver = true;
        UpdateLine();
    }

    protected override void OnPointerExited(PointerRoutedEventArgs e)
    {
        base.OnPointerExited(e);
        _pointerOver = false;
        UpdateLine();
    }

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Parent is not Grid grid || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !TryGetColumns(out var left, out var right))
            return;
        _startX = e.GetCurrentPoint(grid).Position.X;
        _startLeft = left.ActualWidth;
        _startRight = right.ActualWidth;
        _dragging = CapturePointer(e.Pointer);
        if (_dragging)
        {
            _cursorHost = grid;
            _hostCursor = GetProtectedCursor(grid);
            SetProtectedCursor(grid, SizeCursor);
            UpdateLine();
        }
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerRoutedEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging && Parent is Grid grid)
        {
            // The bar only: the columns follow on release.
            _offset.X = Clamp(_startLeft, _startRight, e.GetCurrentPoint(grid).Position.X - _startX) - _startLeft;
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging)
            return;
        ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    // After a release, and when the capture is taken away (the window lost focus): either way the bar stays where it
    // was let go, as with Unigram's grip.
    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndDrag(apply: true);
    }

    private void EndDrag(bool apply)
    {
        if (!_dragging)
            return;
        _dragging = false;
        var delta = _offset.X;
        _offset.X = 0;
        if (_cursorHost != null)
        {
            SetProtectedCursor(_cursorHost, _hostCursor);
            _cursorHost = null;
            _hostCursor = null;
        }
        UpdateLine();
        if (!apply || delta == 0)
            return;
        Move(_startLeft, _startRight, delta);
        Resized?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The line: accent while dragged, faint under the pointer, otherwise not drawn.</summary>
    private void UpdateLine()
    {
        var key = _dragging ? "AccentFillColorDefaultBrush" : "ControlStrongFillColorDefaultBrush";
        if (Application.Current.Resources.TryGetValue(key, out var brush) && brush is Brush fill)
            _line.Fill = fill;
        _line.Opacity = _dragging || _pointerOver ? 1 : 0;
    }

    // ProtectedCursor can only be set by the element itself; the grid's is borrowed for the drag through the
    // projection's own accessors, which the compiler binds by name and Native AOT keeps.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_ProtectedCursor")]
    private static extern void SetProtectedCursor(UIElement element, InputCursor? value);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_ProtectedCursor")]
    private static extern InputCursor? GetProtectedCursor(UIElement element);

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);
        var step = e.Key switch
        {
            VirtualKey.Left => -KeyStep,
            VirtualKey.Right => KeyStep,
            _ => 0
        };
        if (step == 0 || _dragging || !TryGetColumns(out var left, out var right))
            return;
        if (FlowDirection == FlowDirection.RightToLeft)
            step = -step;
        Move(left.ActualWidth, right.ActualWidth, step);
        Resized?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    /// <summary>Moves the bar by <paramref name="delta"/> from the given widths, within the columns' minimum widths.</summary>
    private void Move(double left, double right, double delta)
    {
        if (!TryGetColumns(out var leftColumn, out var rightColumn))
            return;
        var total = left + right;
        if (total - rightColumn.MinWidth < leftColumn.MinWidth)
            return;
        var newLeft = Clamp(left, right, delta);
        // Star widths in pixels keep the share when the window is resized later.
        leftColumn.Width = new GridLength(newLeft, GridUnitType.Star);
        rightColumn.Width = new GridLength(total - newLeft, GridUnitType.Star);
        // Laid out now, so whoever handles Resized reads the new actual widths.
        (Parent as UIElement)?.UpdateLayout();
    }

    /// <summary>The left column's width after a move by <paramref name="delta"/>, within both minimum widths.</summary>
    private double Clamp(double left, double right, double delta)
    {
        if (!TryGetColumns(out var leftColumn, out var rightColumn))
            return left;
        var maxLeft = left + right - rightColumn.MinWidth;
        return maxLeft < leftColumn.MinWidth ? left : Math.Clamp(left + delta, leftColumn.MinWidth, maxLeft);
    }

    private bool TryGetColumns(out ColumnDefinition left, out ColumnDefinition right)
    {
        left = right = null!;
        if (Parent is not Grid grid)
            return false;
        var column = Grid.GetColumn(this);
        if (column < 1 || column + 1 >= grid.ColumnDefinitions.Count)
            return false;
        left = grid.ColumnDefinitions[column - 1];
        right = grid.ColumnDefinitions[column + 1];
        return true;
    }
}
