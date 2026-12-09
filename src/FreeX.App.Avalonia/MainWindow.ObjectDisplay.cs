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

        var chartIndex = 1;
        foreach (var chart in sheet.Charts)
        {
            if (chart.IsVisible)
            {
                var left = headerLeft + (chart.Left * zoomFactor);
                var top = headerTop + (chart.Top * zoomFactor);
                var width = Math.Max(24, chart.Width * zoomFactor);
                var height = Math.Max(18, chart.Height * zoomFactor);
                if (DrawingObjectViewportPlanner.ShouldDisplayObjectRect(
                        new LayoutRect(left, top, width, height),
                        0,
                        overlay.Width,
                        overlay.Height))
                {
                    AddObjectPlaceholder(
                        overlay,
                        left,
                        top,
                        width,
                        height,
                        DrawingObjectViewportPlanner.CreateObjectPlaceholderLabel("Chart", chart.Name, chartIndex),
                        1,
                        $"WorksheetPlaceholderChart{chart.Id:N}");
                }
            }

            chartIndex++;
        }

        var drawingObjectsById = (viewport.DrawingObjects ?? [])
            .ToDictionary(item => (item.Kind, item.Id));

        var shapeIndex = 1;
        foreach (var shape in sheet.DrawingShapes)
        {
            if (drawingObjectsById.TryGetValue((SelectionPaneObjectKind.Shape, shape.Id), out var bounds))
            {
                AddAnchoredObjectPlaceholder(
                    overlay, viewport, bounds, showHeadings, zoomFactor,
                    "Shape", shape.Name, shapeIndex);
            }

            shapeIndex++;
        }

        var pictureIndex = 1;
        foreach (var picture in sheet.Pictures)
        {
            if (drawingObjectsById.TryGetValue((SelectionPaneObjectKind.Picture, picture.Id), out var bounds))
            {
                AddAnchoredObjectPlaceholder(
                    overlay, viewport, bounds, showHeadings, zoomFactor,
                    "Picture", picture.Name, pictureIndex);
            }

            pictureIndex++;
        }

        var textBoxIndex = 1;
        foreach (var textBox in sheet.TextBoxes)
        {
            if (drawingObjectsById.TryGetValue((SelectionPaneObjectKind.TextBox, textBox.Id), out var bounds))
            {
                AddAnchoredObjectPlaceholder(
                    overlay, viewport, bounds, showHeadings, zoomFactor,
                    "Text Box", textBox.Name, textBoxIndex);
            }

            textBoxIndex++;
        }

        var nativeVisualFilters = SlicerTimelinePanePlanner.GetNativeVisualFilters(_session.Workbook, sheet);
        var slicerIndex = 1;
        foreach (var slicer in nativeVisualFilters.Slicers)
        {
            if (slicer.DrawingAnchor is { } anchor &&
                TryResolveAnchorBounds(viewport, anchor, showHeadings, zoomFactor, out var bounds))
            {
                AddObjectPlaceholder(
                    overlay,
                    bounds.Left,
                    bounds.Top,
                    Math.Max(DrawingObjectViewportPlanner.MinimumNativeControlWidth, bounds.Width),
                    Math.Max(DrawingObjectViewportPlanner.MinimumNativeControlHeight, bounds.Height),
                    DrawingObjectViewportPlanner.CreateObjectPlaceholderLabel(
                        "Slicer",
                        slicer.DrawingShapeName ?? slicer.Caption ?? slicer.Name,
                        slicerIndex),
                    1,
                    $"WorksheetPlaceholderSlicer{slicerIndex}");
            }

            slicerIndex++;
        }

        var timelineIndex = 1;
        foreach (var timeline in nativeVisualFilters.Timelines)
        {
            if (timeline.DrawingAnchor is { } anchor &&
                TryResolveAnchorBounds(viewport, anchor, showHeadings, zoomFactor, out var bounds))
            {
                AddObjectPlaceholder(
                    overlay,
                    bounds.Left,
                    bounds.Top,
                    Math.Max(DrawingObjectViewportPlanner.MinimumNativeControlWidth, bounds.Width),
                    Math.Max(DrawingObjectViewportPlanner.MinimumNativeControlHeight, bounds.Height),
                    DrawingObjectViewportPlanner.CreateObjectPlaceholderLabel(
                        "Timeline",
                        timeline.DrawingShapeName ?? timeline.Caption ?? timeline.Name,
                        timelineIndex),
                    1,
                    $"WorksheetPlaceholderTimeline{timelineIndex}");
            }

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

        AddObjectPlaceholder(
            overlay,
            left,
            top,
            width,
            height,
            DrawingObjectViewportPlanner.CreateObjectPlaceholderLabel(objectType, objectName, index),
            1,
            $"WorksheetPlaceholder{drawingObject.Kind}{drawingObject.Id:N}");
    }
}
