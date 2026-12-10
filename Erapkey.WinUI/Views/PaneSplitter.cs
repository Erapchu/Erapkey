using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using VirtualKey = Windows.System.VirtualKey;

namespace Erapkey.WinUI.Views;

/// <summary>
/// A vertical bar in a grid column of its own that shares the width between the star columns on either side:
/// dragged with the mouse, or moved by the arrow keys when it has focus.
/// </summary>
/// <remarks>
/// In place of the toolkit's GridSplitter, which crashes in a Native AOT build: it unboxes the column width read back
/// from <see cref="ColumnDefinition.WidthProperty"/>, and that cast fails under AOT (CommunityToolkit/Windows #612,
/// still in 8.3.261208). Here the widths come from <see cref="ColumnDefinition.ActualWidth"/> and are only written.
/// </remarks>
public sealed partial class PaneSplitter : UserControl
{
    private const double KeyStep = 16;

    private double _startX;
    private double _startLeft;
    private double _startRight;
    private bool _dragging;

    public PaneSplitter()
    {
        Content = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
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

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Parent is not Grid grid || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !TryGetColumns(out var left, out var right))
            return;
        _startX = e.GetCurrentPoint(grid).Position.X;
        _startLeft = left.ActualWidth;
        _startRight = right.ActualWidth;
        _dragging = CapturePointer(e.Pointer);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerRoutedEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging && Parent is Grid grid)
        {
            Move(_startLeft, _startRight, e.GetCurrentPoint(grid).Position.X - _startX);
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

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!_dragging)
            return;
        _dragging = false;
        Resized?.Invoke(this, EventArgs.Empty);
    }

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
        var minLeft = leftColumn.MinWidth;
        var maxLeft = total - rightColumn.MinWidth;
        if (maxLeft < minLeft)
            return;
        var newLeft = Math.Clamp(left + delta, minLeft, maxLeft);
        // Star widths in pixels keep the share when the window is resized later.
        leftColumn.Width = new GridLength(newLeft, GridUnitType.Star);
        rightColumn.Width = new GridLength(total - newLeft, GridUnitType.Star);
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
