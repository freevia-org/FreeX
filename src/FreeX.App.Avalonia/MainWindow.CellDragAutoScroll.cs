using Avalonia;
using Avalonia.Threading;
using FreeX.App.Presentation.GridInteraction;
using FreeX.App.Presentation.Rendering;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private DispatcherTimer? _cellDragAutoScrollTimer;
    private Point? _cellDragAutoScrollPoint;
    private HeaderResizeKind? _cellDragAutoScrollHeaderKind;

    private void UpdateCellDragAutoScroll(Point point, HeaderResizeKind? headerKind = null)
    {
        _cellDragAutoScrollPoint = point;
        _cellDragAutoScrollHeaderKind = headerKind;
        var request = GetActiveCellDragAutoScrollRequest(point);
        if (!request.HasAnyDirection)
        {
            _cellDragAutoScrollTimer?.Stop();
            return;
        }

        ApplyCellDragAutoScroll(request);
        if (_cellDragAutoScrollTimer is null)
        {
            _cellDragAutoScrollTimer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(100),
            };
            _cellDragAutoScrollTimer.Tick += (_, _) => ContinueCellDragAutoScroll();
            Closed += (_, _) => StopCellDragAutoScroll();
        }
        _cellDragAutoScrollTimer.Start();
    }

    private GridAutoScrollRequest GetActiveCellDragAutoScrollRequest(Point point)
    {
        var request = GetCellDragAutoScrollRequest(point);
        return _cellDragAutoScrollHeaderKind switch
        {
            HeaderResizeKind.Column => new GridAutoScrollRequest(request.HorizontalDirection, 0),
            HeaderResizeKind.Row => new GridAutoScrollRequest(0, request.VerticalDirection),
            _ => request,
        };
    }

    private void ContinueCellDragAutoScroll()
    {
        if (_cellDragSelectionAnchor is not { } anchor || _cellDragAutoScrollPoint is not { } point)
        {
            StopCellDragAutoScroll();
            return;
        }

        var request = GetActiveCellDragAutoScrollRequest(point);
        if (!request.HasAnyDirection)
        {
            _cellDragAutoScrollTimer?.Stop();
            return;
        }

        var oldX = _horizontalWorksheetScrollBar.Value;
        var oldY = _verticalWorksheetScrollBar.Value;
        ApplyCellDragAutoScroll(request);
        if (oldX == _horizontalWorksheetScrollBar.Value && oldY == _verticalWorksheetScrollBar.Value)
        {
            _cellDragAutoScrollTimer?.Stop();
            return;
        }

        // Resolve against the new viewport even if the pointer has not moved.
        var bounds = _sheetGridHost.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;
        var zoom = GetActiveZoomFactor();
        var rowHeader = _session.IsShowingHeadings ? GetRowHeaderWidth(_session.Viewport, zoom) : 0;
        var columnHeader = _session.IsShowingHeadings ? GetColumnHeaderHeight(_session.Viewport, zoom) : 0;
        var left = _session.ActiveSheet.IsRightToLeft ? 0 : rowHeader;
        var right = _session.ActiveSheet.IsRightToLeft ? bounds.Width - rowHeader : bounds.Width;
        if (right <= left || bounds.Height <= columnHeader)
            return;
        if (_cellDragAutoScrollHeaderKind is { } headerKind)
        {
            SelectHeaderDragAt(point, headerKind);
            return;
        }
        var hitPoint = new Point(
            Math.Clamp(point.X, left, Math.Max(left, right - 0.5)),
            Math.Clamp(point.Y, columnHeader, Math.Max(columnHeader, bounds.Height - 0.5)));
        if (_autofillDragging)
        {
            ContinueAutofillDragAt(hitPoint);
            return;
        }
        if (!TryResolveCellAddressFromSheetGridPosition(hitPoint, out var target))
            return;
        if (_selectionMoveDragging)
            ContinueSelectionMoveDragCore(target);
        else if (!TryContinueFormulaRangeSelectionDrag(target) && target != _selectionExtensionCursor)
            SelectRangeFromAnchor(anchor, target);
    }

    private void SelectHeaderDragAt(Point point, HeaderResizeKind kind)
    {
        var bounds = _sheetGridHost.Bounds;
        if (!_session.IsShowingHeadings || bounds.Width <= 0 || bounds.Height <= 0)
            return;
        var zoom = GetActiveZoomFactor();
        var rowHeader = GetRowHeaderWidth(_session.Viewport, zoom);
        var columnHeader = GetColumnHeaderHeight(_session.Viewport, zoom);
        var left = _session.ActiveSheet.IsRightToLeft ? 0 : rowHeader;
        var right = _session.ActiveSheet.IsRightToLeft ? bounds.Width - rowHeader : bounds.Width;
        if (right <= left || bounds.Height <= columnHeader)
            return;
        var geometry = CreateAvaloniaViewportGeometrySettings(_session.Viewport, showHeadings: true, zoomFactor: zoom);
        if (kind == HeaderResizeKind.Column &&
            ViewportGeometryPlanner.HitTestProjectedColumn(_session.Viewport,
                Math.Clamp(point.X, left, right - 0.5), geometry) is { } column)
            SelectEntireColumnFromHeaderDrag(column, _headerSelectionDragAnchorIndex);
        else if (kind == HeaderResizeKind.Row &&
            ViewportGeometryPlanner.HitTestProjectedRow(_session.Viewport,
                Math.Clamp(point.Y, columnHeader, bounds.Height - 0.5), geometry) is { } row)
            SelectEntireRowFromHeaderDrag(row, _headerSelectionDragAnchorIndex);
    }

    private void StopCellDragAutoScroll()
    {
        _cellDragAutoScrollTimer?.Stop();
        _cellDragAutoScrollPoint = null;
        _cellDragAutoScrollHeaderKind = null;
    }

    private void PreserveHeaderDragViewport(Action select)
    {
        var origin = _session.ViewportOrigin;
        select();
        // Selecting a whole row or column normally reveals its normalized start.
        // During a drag that start can be far outside the viewport.
        if (_session.SetViewportOrigin(origin.TopRow, origin.LeftCol))
            RefreshShellForViewportPan("Ready");
    }
}
