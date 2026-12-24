using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using global::Windows.ApplicationModel.DataTransfer;
using global::Windows.Foundation;

namespace TrayControlForServers.Controls;

/// <summary>
/// Lets the items of one list be dragged with a mouse or pen to change their order; a line shows where the
/// item would land. Touch is left to scrolling, so a list also needs another way to move an item.
/// </summary>
/// <param name="sideBySide">True when items follow each other to the right, false when downwards.</param>
/// <param name="moved">Runs after a drop with the dragged item, the one it was dropped on, and whether it goes after that one.</param>
public sealed class ReorderDrag(bool sideBySide, Action<string, string, bool> moved)
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>How far the pointer moves before a press becomes a drag, so a click with an unsteady hand stays one.</summary>
    private const double Threshold = 6;

    private const double LineThickness = 3;

    /// <summary>The item being dragged now. A drag from anywhere else leaves it null and is refused.</summary>
    private string? _dragged;

    /// <param name="item">The whole item. It needs a Grid as its content, for the line.</param>
    /// <param name="id">What <c>moved</c> calls it.</param>
    /// <param name="handles">The parts of the item a drag can start on; its buttons are best left out.</param>
    public void Attach(UserControl item, Grid content, string id, params UIElement[] handles)
    {
        Point? pressedAt = null;
        foreach (var handle in handles)
        {
            // A button marks its presses as handled, so ask for those too.
            handle.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
            {
                var point = e.GetCurrentPoint(item);
                bool canDrag = e.Pointer.PointerDeviceType != PointerDeviceType.Touch && point.Properties.IsLeftButtonPressed;
                pressedAt = canDrag ? point.Position : null;
            }), true);
            handle.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => pressedAt = null), true);
            handle.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(async (_, e) =>
            {
                var point = e.GetCurrentPoint(item);
                if (pressedAt is not { } start || Distance(start, point.Position) < Threshold)
                {
                    return;
                }

                pressedAt = null;
                _dragged = id;

                // A pressed button holds the pointer; let go, or the release would also count as its click.
                handle.ReleasePointerCaptures();
                try
                {
                    await item.StartDragAsync(point);
                }
                catch (Exception ex)
                {
                    // The list was rebuilt meanwhile, or Windows refused the drag; the order simply stays.
                    Logger.Warn(ex, "Couldn't drag {Item}", id);
                }
                finally
                {
                    _dragged = null;
                }
            }), true);
        }

        item.DragStarting += (_, e) =>
        {
            e.Data.RequestedOperation = DataPackageOperation.Move;
            e.Data.SetText(id);
        };

        AcceptDrops(item, content, id);
    }

    private void AcceptDrops(UserControl item, Grid content, string id)
    {
        var line = new Border
        {
            Background = ServerVisuals.Brush("AccentFillColorDefaultBrush"),
            CornerRadius = new CornerRadius(LineThickness / 2),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        content.Children.Add(line);

        item.AllowDrop = true;
        item.DragOver += (_, e) =>
        {
            if (_dragged == null || _dragged == id)
            {
                return;
            }

            e.AcceptedOperation = DataPackageOperation.Move;
            e.DragUIOverride.IsCaptionVisible = false;
            e.DragUIOverride.IsGlyphVisible = false;
            ShowLine(line, IsAfter(item, e));
        };
        item.DragLeave += (_, _) => line.Visibility = Visibility.Collapsed;
        item.Drop += (_, e) =>
        {
            line.Visibility = Visibility.Collapsed;
            if (_dragged is { } dragged && dragged != id)
            {
                // After this event: the move rebuilds the list, and with it the item being dropped on.
                bool after = IsAfter(item, e);
                item.DispatcherQueue.TryEnqueue(() => moved(dragged, id, after));
            }
        };
    }

    /// <summary>True when the pointer is over the item's second half.</summary>
    private bool IsAfter(FrameworkElement item, DragEventArgs e)
    {
        var position = e.GetPosition(item);
        return sideBySide ? position.X > item.ActualWidth / 2 : position.Y > item.ActualHeight / 2;
    }

    private void ShowLine(Border line, bool after)
    {
        if (sideBySide)
        {
            line.Width = LineThickness;
            line.HorizontalAlignment = after ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        }
        else
        {
            line.Height = LineThickness;
            line.VerticalAlignment = after ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        }

        line.Visibility = Visibility.Visible;
    }

    private static double Distance(Point a, Point b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}
