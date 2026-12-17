using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;
using FreeX.App.Presentation.DrawingInteraction;
using FreeX.App.Presentation.DrawingUI;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private void AddOleObjectResizeHandles(Canvas overlay, ViewportModel viewport, Guid id, LayoutRect rect)
    {
        foreach (var kind in DrawingObjectResizeHandleKinds)
        {
            var center = ObjectDragPlanner.RotateHandleCenter(kind, rect, 0);
            var handle = new Rectangle
            {
                Width = DrawingObjectHandleSize,
                Height = DrawingObjectHandleSize,
                Fill = Brushes.White,
                Stroke = Brushes.DodgerBlue,
                StrokeThickness = 1,
                Cursor = DrawingObjectDragCursor(kind),
            };
            handle.ZIndex = GetOleAwareDrawingZIndex(overlay, SelectionPaneObjectKind.OleObject, id);
            Canvas.SetLeft(handle, center.X - DrawingObjectHandleSize / 2);
            Canvas.SetTop(handle, center.Y - DrawingObjectHandleSize / 2);
            handle.PointerPressed += (_, args) =>
            {
                if (args.GetCurrentPoint(handle).Properties.IsLeftButtonPressed)
                    BeginOleObjectDrag(handle, overlay, args, id, viewport, rect, kind);
            };
            overlay.Children.Add(handle);
        }
    }

    private void BeginOleObjectDrag(
        Control capture, Canvas overlay, PointerPressedEventArgs press, Guid id,
        ViewportModel viewport, LayoutRect rect, ObjectDragKind kind)
    {
        var start = press.GetCurrentPoint(overlay).Position;
        var current = rect;
        var valid = false;
        var preview = new Rectangle
        {
            Stroke = Brushes.DodgerBlue,
            StrokeThickness = 2,
            IsHitTestVisible = false,
        };
        void RemoveHandlers()
        {
            capture.PointerMoved -= Move;
            capture.PointerReleased -= Release;
            capture.PointerCaptureLost -= Lost;
            overlay.Children.Remove(preview);
        }
        void Move(object? sender, PointerEventArgs args)
        {
            var p = args.GetCurrentPoint(overlay).Position;
            var transform = ObjectDragPlanner.CalculateDragTransform(kind, rect,
                new LayoutPoint(start.X, start.Y), new LayoutPoint(p.X, p.Y));
            current = transform.Rect;
            valid = !transform.CrossedHorizontally && !transform.CrossedVertically &&
                (p.X != start.X || p.Y != start.Y);
            if (!overlay.Children.Contains(preview))
                overlay.Children.Add(preview);
            Canvas.SetLeft(preview, current.X);
            Canvas.SetTop(preview, current.Y);
            preview.Width = Math.Max(1, current.Width);
            preview.Height = Math.Max(1, current.Height);
            args.Handled = true;
        }
        void Release(object? sender, PointerReleasedEventArgs args)
        {
            RemoveHandlers();
            args.Pointer.Capture(null);
            if (valid && OleObjectAnchorPlanner.TryCreateRange(viewport, _session.ActiveSheet.Id, current,
                    CreateAvaloniaViewportGeometrySettings(viewport, _session.ActiveSheet.ShowHeadings, GetActiveZoomFactor()),
                    out var anchor) && anchor is not null &&
                _selectedDrawingObjectKind == SelectionPaneObjectKind.OleObject && _selectedDrawingObjectId == id)
            {
                var result = _session.ExecuteReviewCommand(new SetOleObjectAnchorCommand(_session.ActiveSheet.Id, id, anchor));
                RefreshShell(result.Success ? "Ready" : result.ErrorMessage ?? "Unable to move object");
            }
            else
                RefreshShell(string.Empty);
            args.Handled = true;
        }
        void Lost(object? sender, PointerCaptureLostEventArgs args) => RemoveHandlers();
        capture.PointerMoved += Move;
        capture.PointerReleased += Release;
        capture.PointerCaptureLost += Lost;
        press.Pointer.Capture(capture);
        press.Handled = true;
    }
}
