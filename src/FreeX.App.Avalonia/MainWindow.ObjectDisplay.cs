using Avalonia.Controls;

using FreeX.App.Presentation.DrawingUI;
using FreeX.App.Presentation.SlicerTimeline;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private void AddWorksheetObjectPlaceholders(
        Canvas overlay,
        ViewportModel viewport,
        bool showHeadings,
        double zoomFactor)
    {
        var sheet = _session.ActiveSheet;
        var headerLeft = showHeadings ? GetRowHeaderWidth(viewport, zoomFactor) : 0;
        var headerTop = showHeadings ? GetColumnHeaderHeight(viewport, zoomFactor) : 0;
        var (scrollLeft, scrollTop) = GetChartScrollOffset(sheet);

        var chartIndex = 1;
        foreach (var chart in sheet.Charts)
        {
            if (chart.IsVisible)
            {
                var width = Math.Max(24, chart.Width * zoomFactor);
                var height = Math.Max(18, chart.Height * zoomFactor);
                var availableWidth = Math.Max(0, (overlay.Width - headerLeft) / zoomFactor);
                var availableHeight = Math.Max(0, (overlay.Height - headerTop) / zoomFactor);
                foreach (var horizontal in ChartPaneBands(scrollLeft.Body, scrollLeft.PinnedBand, availableWidth))
                foreach (var vertical in ChartPaneBands(scrollTop.Body, scrollTop.PinnedBand, availableHeight))
                {
                    var x = chart.Left - horizontal.Shift;
                    var y = chart.Top - vertical.Shift;
                    if (x + width / zoomFactor <= horizontal.Start || y + height / zoomFactor <= vertical.Start ||
                        x >= horizontal.Start + horizontal.Extent || y >= vertical.Start + vertical.Extent)
                        continue;

                    var clip = scrollLeft.PinnedBand > 0 || scrollTop.PinnedBand > 0
                        ? new DrawingPaneClip(horizontal.Start, vertical.Start, horizontal.Extent, vertical.Extent)
                        : null;
                    var order = new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Chart, chart.Id);
                    AddObjectPlaceholder(GetOrderedDrawingPaneLayer(overlay, viewport, clip, showHeadings, zoomFactor, order),
                        headerLeft + x * zoomFactor, headerTop + y * zoomFactor, width, height,
                        DrawingObjectViewportPlanner.CreateObjectPlaceholderLabel("Chart", chart.Name, chartIndex),
                        1, $"WorksheetPlaceholderChart{chart.Id:N}", order);
                }
            }
            chartIndex++;
        }

        var drawingObjectsById = (viewport.DrawingObjects ?? []).ToLookup(item => (item.Kind, item.Id));
        var shapeIndex = 1;
        foreach (var shape in sheet.DrawingShapes)
        {
            foreach (var bounds in drawingObjectsById[(SelectionPaneObjectKind.Shape, shape.Id)])
                AddAnchoredObjectPlaceholder(overlay, viewport, bounds, showHeadings, zoomFactor, "Shape", shape.Name, shapeIndex);
            shapeIndex++;
        }

        var pictureIndex = 1;
        foreach (var picture in sheet.Pictures)
        {
            foreach (var bounds in drawingObjectsById[(SelectionPaneObjectKind.Picture, picture.Id)])
                AddAnchoredObjectPlaceholder(overlay, viewport, bounds, showHeadings, zoomFactor, "Picture", picture.Name, pictureIndex);
            pictureIndex++;
        }

        var textBoxIndex = 1;
        foreach (var textBox in sheet.TextBoxes)
        {
            foreach (var bounds in drawingObjectsById[(SelectionPaneObjectKind.TextBox, textBox.Id)])
                AddAnchoredObjectPlaceholder(overlay, viewport, bounds, showHeadings, zoomFactor, "Text Box", textBox.Name, textBoxIndex);
            textBoxIndex++;
        }

        var oleIndex = 0;
        foreach (var ole in sheet.OleObjects)
        {
            oleIndex++;
            if (!ole.IsVisible || !FreeX.App.Presentation.Drawing.OleObjectPreviewPlanner.TryCreateAnchorRange(ole, out var anchor) || anchor is null)
                continue;

            var order = new DrawingObjectZOrderEntry(SelectionPaneObjectKind.OleObject, ole.Id);
            foreach (var (bounds, clip) in ResolveDrawingPaneBounds(sheet, viewport, anchor, showHeadings,
                         zoomFactor, wholeCells: false, minimumWidth: 24, minimumHeight: 18,
                         showFormulas: _session.IsShowingFormulas))
            {
                AddObjectPlaceholder(GetOrderedDrawingPaneLayer(overlay, viewport, clip, showHeadings, zoomFactor, order),
                    bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                    DrawingObjectViewportPlanner.CreateObjectPlaceholderLabel("Object", ole.FileName ?? ole.ShapeName ?? ole.ProgId, oleIndex),
                    1, $"WorksheetPlaceholderOleObject{ole.Id:N}", order);
            }
        }

        var nativeVisualFilters = SlicerTimelinePanePlanner.GetNativeVisualFilters(_session.Workbook, sheet);
        var slicerIndex = 1;
        foreach (var slicer in nativeVisualFilters.Slicers)
        {
            if (slicer.DrawingAnchor is { } anchor)
                foreach (var (bounds, clip) in ResolveDrawingPaneBounds(sheet, viewport, anchor, showHeadings, zoomFactor,
                             wholeCells: false, minimumWidth: DrawingObjectViewportPlanner.MinimumNativeControlWidth,
                             minimumHeight: DrawingObjectViewportPlanner.MinimumNativeControlHeight, showFormulas: _session.IsShowingFormulas))
                    AddObjectPlaceholder(GetDrawingPaneLayer(overlay, viewport, clip, showHeadings, zoomFactor),
                        bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                        DrawingObjectViewportPlanner.CreateObjectPlaceholderLabel(
                            "Slicer", slicer.DrawingShapeName ?? slicer.Caption ?? slicer.Name, slicerIndex),
                        1, $"WorksheetPlaceholderSlicer{slicerIndex}");
            slicerIndex++;
        }

        var timelineIndex = 1;
        foreach (var timeline in nativeVisualFilters.Timelines)
        {
            if (timeline.DrawingAnchor is { } anchor)
                foreach (var (bounds, clip) in ResolveDrawingPaneBounds(sheet, viewport, anchor, showHeadings, zoomFactor,
                             wholeCells: false, minimumWidth: DrawingObjectViewportPlanner.MinimumNativeControlWidth,
                             minimumHeight: DrawingObjectViewportPlanner.MinimumNativeControlHeight, showFormulas: _session.IsShowingFormulas))
                    AddObjectPlaceholder(GetDrawingPaneLayer(overlay, viewport, clip, showHeadings, zoomFactor),
                        bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                        DrawingObjectViewportPlanner.CreateObjectPlaceholderLabel(
                            "Timeline", timeline.DrawingShapeName ?? timeline.Caption ?? timeline.Name, timelineIndex),
                        1, $"WorksheetPlaceholderTimeline{timelineIndex}");
            timelineIndex++;
        }
    }

    private void AddAnchoredObjectPlaceholder(
        Canvas overlay,
        ViewportModel viewport,
        DrawingObjectBounds drawingObject,
        bool showHeadings,
        double zoomFactor,
        string objectType,
        string? objectName,
        int index)
    {
        if (!TryGetDisplayedDrawingObjectBounds(
                viewport,
                drawingObject,
                showHeadings,
                zoomFactor,
                out var left,
                out var top,
                out var width,
                out var height))
        {
            return;
        }

        width = Math.Max(24, width);
        height = Math.Max(18, height);
        if (!DrawingObjectViewportPlanner.ShouldDisplayObjectRect(
                new LayoutRect(left, top, width, height),
                drawingObject.RotationDegrees,
                overlay.Width,
                overlay.Height))
        {
            return;
        }

        var order = new DrawingObjectZOrderEntry(drawingObject.Kind, drawingObject.Id);
        AddObjectPlaceholder(
            GetOrderedDrawingPaneLayer(overlay, viewport, drawingObject.PaneClip, showHeadings, zoomFactor, order),
            left,
            top,
            width,
            height,
            DrawingObjectViewportPlanner.CreateObjectPlaceholderLabel(objectType, objectName, index),
            1,
            $"WorksheetPlaceholder{drawingObject.Kind}{drawingObject.Id:N}", order, drawingObject.RotationDegrees);
    }
}
