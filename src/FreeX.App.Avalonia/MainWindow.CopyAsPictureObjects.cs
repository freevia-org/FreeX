using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Controls.Shapes;

using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Drawing;
using FreeX.App.Presentation.DrawingUI;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.PivotUI;
using FreeX.App.Presentation.SlicerTimeline;
using FreeX.App.Services;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    /// <summary>
    /// Adds the passive worksheet objects visible in a screen-picture range. This intentionally
    /// uses the model renderers directly instead of the live selectable overlay, which carries
    /// selection adorners, event handlers, inline editors, and chart-selection bookkeeping.
    /// </summary>
    private Canvas CreateScreenPictureObjectOverlay(
        ViewportModel viewport,
        ScreenPictureViewportPlan plan,
        double zoomFactor,
        ICollection<IDisposable> ownedResources)
    {
        var overlay = new Canvas
        {
            Width = plan.PixelWidth,
            Height = plan.PixelHeight,
            ClipToBounds = true,
            IsHitTestVisible = false,
        };
        AutomationProperties.SetAutomationId(overlay, "ScreenPictureObjectOverlay");

        switch (_optionsRuntimeSession.LiveOptions.ObjectsDisplay)
        {
            case AppOptionsObjectDisplay.Nothing:
                return overlay;
            case AppOptionsObjectDisplay.Placeholders:
                AddScreenPicturePlaceholders(overlay, viewport, plan, zoomFactor);
                return overlay;
        }

        // WPF puts slicers/timelines between ordinary objects when no explicit z-order has been
        // authored; with an explicit order, they remain below the ordered drawing layer.
        var objectVisuals = new Dictionary<DrawingObjectZOrderEntry, Control>();
        foreach (var (id, visual) in CreateScreenPictureChartVisuals(viewport, plan, zoomFactor))
            objectVisuals[new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Chart, id)] = visual;

        foreach (var renderPlan in DrawingObjectRenderPlanner.Plan(viewport))
        {
            var bounds = renderPlan.Bounds;
            var width = Math.Max(1, bounds.Width * zoomFactor);
            var height = Math.Max(1, bounds.Height * zoomFactor);
            var visual = CreateDrawingObjectVisual(
                renderPlan,
                width,
                height,
                _session.Workbook.Theme,
                _session.ActiveSheet.IsRightToLeft);
            AutomationProperties.SetAutomationId(visual, $"ScreenPictureDrawingObject{bounds.Kind}{bounds.Id:N}");
            Canvas.SetLeft(visual, bounds.Left * zoomFactor);
            Canvas.SetTop(visual, bounds.Top * zoomFactor);
            objectVisuals[new DrawingObjectZOrderEntry(bounds.Kind, bounds.Id)] = visual;
        }
        AddScreenPictureOleObjectVisuals(objectVisuals, viewport, zoomFactor, ownedResources);

        var sheet = _session.ActiveSheet;
        if (sheet.DrawingObjectZOrder.Count > 0)
        {
            AddScreenPictureSlicerTimelineVisuals(overlay, viewport, zoomFactor);
            AddObjectsInRecordedZOrder(overlay, sheet, objectVisuals);
        }
        else
        {
            AddObjectsOfKind(overlay, objectVisuals, SelectionPaneObjectKind.Chart, SelectionPaneObjectKind.Shape);
            AddScreenPictureSlicerTimelineVisuals(overlay, viewport, zoomFactor);
            AddObjectsOfKind(overlay, objectVisuals, SelectionPaneObjectKind.Picture, SelectionPaneObjectKind.TextBox);
            AddObjectsOfKind(overlay, objectVisuals, SelectionPaneObjectKind.OleObject);
        }

        AddScreenPictureFormControlVisuals(overlay, viewport, zoomFactor);
        return overlay;
    }

    private void AddScreenPicturePlaceholders(
        Canvas overlay,
        ViewportModel viewport,
        ScreenPictureViewportPlan plan,
        double zoomFactor)
    {
        var sheet = _session.ActiveSheet;
        var chartOriginLeft = ScreenPictureChartOriginLeft(sheet, plan.Range);
        var chartOriginTop = ChartAnchorGeometry.SumRowPixels(sheet, 1, plan.Range.Start.Row - 1);

        var index = 1;
        foreach (var chart in sheet.Charts)
        {
            var left = chart.Left - chartOriginLeft;
            var top = chart.Top - chartOriginTop;
            var width = Math.Max(24, chart.Width);
            var height = Math.Max(18, chart.Height);
            if (chart.IsVisible && ShouldDisplayScreenPicturePlaceholder(
                    left, top, width, height, rotationDegrees: 0, zoomFactor, plan))
            {
                AddObjectPlaceholder(overlay, left, top, width, height,
                    DrawingObjectViewportPlanner.CreateObjectPlaceholderLabel("Chart", chart.Name, index), zoomFactor,
                    $"ScreenPicturePlaceholderChart{chart.Id:N}", new(SelectionPaneObjectKind.Chart, chart.Id));
            }
            index++;
        }

        foreach (var drawingObject in viewport.DrawingObjects ?? [])
        {
            var (objectType, objectIndex, objectName) = drawingObject.Kind switch
            {
                SelectionPaneObjectKind.Shape => (
                    "Shape",
                    sheet.DrawingShapes.FindIndex(item => item.Id == drawingObject.Id) + 1,
                    sheet.DrawingShapes.FirstOrDefault(item => item.Id == drawingObject.Id)?.Name),
                SelectionPaneObjectKind.Picture => (
                    "Picture",
                    sheet.Pictures.FindIndex(item => item.Id == drawingObject.Id) + 1,
                    sheet.Pictures.FirstOrDefault(item => item.Id == drawingObject.Id)?.Name),
                SelectionPaneObjectKind.TextBox => (
                    "Text Box",
                    sheet.TextBoxes.FindIndex(item => item.Id == drawingObject.Id) + 1,
                    sheet.TextBoxes.FirstOrDefault(item => item.Id == drawingObject.Id)?.Name),
                _ => (string.Empty, 0, (string?)null),
            };
            if (objectType.Length == 0 || objectIndex <= 0)
                continue;

            var width = Math.Max(24, drawingObject.Width);
            var height = Math.Max(18, drawingObject.Height);
            if (ShouldDisplayScreenPicturePlaceholder(
                    drawingObject.Left,
                    drawingObject.Top,
                    width,
                    height,
                    drawingObject.RotationDegrees,
                    zoomFactor,
                    plan))
            {
                AddObjectPlaceholder(overlay, drawingObject.Left, drawingObject.Top, width, height,
                    DrawingObjectViewportPlanner.CreateObjectPlaceholderLabel(objectType, objectName, objectIndex),
                    zoomFactor,
                    $"ScreenPicturePlaceholder{drawingObject.Kind}{drawingObject.Id:N}", new(drawingObject.Kind, drawingObject.Id),
                    drawingObject.RotationDegrees);
            }
        }

        var oleIndex = 0;
        foreach (var ole in sheet.OleObjects)
        {
            oleIndex++;
            if (!ole.IsVisible || !OleObjectPreviewPlanner.TryCreateAnchorRange(ole, out var anchor) || anchor is null ||
                !TryResolveScreenPictureAnchorBounds(viewport, anchor, zoomFactor, wholeCells: false,
                    minimumWidth: 1, minimumHeight: 1, out var bounds))
                continue;

            AddObjectPlaceholder(overlay, bounds.Left / zoomFactor, bounds.Top / zoomFactor,
                bounds.Width / zoomFactor, bounds.Height / zoomFactor,
                DrawingObjectViewportPlanner.CreateObjectPlaceholderLabel("Object", ole.FileName ?? ole.ShapeName ?? ole.ProgId, oleIndex),
                zoomFactor, $"ScreenPicturePlaceholderOleObject{ole.Id:N}", new(SelectionPaneObjectKind.OleObject, ole.Id));
        }

        // Match the worksheet stacking order for the same objects in the captured range.
        if (sheet.DrawingObjectZOrder.Count > 0)
        {
            var ordered = overlay.Children.Where(child => child.Tag is DrawingObjectZOrderEntry)
                .ToDictionary(child => (DrawingObjectZOrderEntry)child.Tag!, child => child);
            foreach (var child in ordered.Values)
                overlay.Children.Remove(child);
            AddObjectsInRecordedZOrder(overlay, sheet, ordered);
        }

        var nativeFilters = SlicerTimelinePanePlanner.GetNativeVisualFilters(_session.Workbook, _session.ActiveSheet);
        index = 1;
        foreach (var slicer in nativeFilters.Slicers)
        {
            if (slicer.DrawingAnchor is { } anchor &&
                TryResolveScreenPictureAnchorBounds(viewport, anchor, zoomFactor, wholeCells: false,
                    minimumWidth: 80 * zoomFactor, minimumHeight: 44 * zoomFactor, out var bounds))
            {
                var name = slicer.DrawingShapeName ?? slicer.Caption ?? slicer.Name;
                var left = bounds.Left / zoomFactor;
                var top = bounds.Top / zoomFactor;
                var width = Math.Max(80, bounds.Width / zoomFactor);
                var height = Math.Max(44, bounds.Height / zoomFactor);
                if (ShouldDisplayScreenPicturePlaceholder(left, top, width, height, 0, zoomFactor, plan))
                {
                    AddObjectPlaceholder(overlay, left, top, width, height,
                        DrawingObjectViewportPlanner.CreateObjectPlaceholderLabel("Slicer", name, index), zoomFactor,
                        $"ScreenPicturePlaceholderSlicer{index}");
                }
            }
            index++;
        }

        index = 1;
        foreach (var timeline in nativeFilters.Timelines)
        {
            if (timeline.DrawingAnchor is { } anchor &&
                TryResolveScreenPictureAnchorBounds(viewport, anchor, zoomFactor, wholeCells: false,
                    minimumWidth: 80 * zoomFactor, minimumHeight: 44 * zoomFactor, out var bounds))
            {
                var name = timeline.DrawingShapeName ?? timeline.Caption ?? timeline.Name;
                var left = bounds.Left / zoomFactor;
                var top = bounds.Top / zoomFactor;
                var width = Math.Max(80, bounds.Width / zoomFactor);
                var height = Math.Max(44, bounds.Height / zoomFactor);
                if (ShouldDisplayScreenPicturePlaceholder(left, top, width, height, 0, zoomFactor, plan))
                {
                    AddObjectPlaceholder(overlay, left, top, width, height,
                        DrawingObjectViewportPlanner.CreateObjectPlaceholderLabel("Timeline", name, index), zoomFactor,
                        $"ScreenPicturePlaceholderTimeline{index}");
                }
            }
            index++;
        }
    }

    private static bool ShouldDisplayScreenPicturePlaceholder(
        double left,
        double top,
        double width,
        double height,
        double rotationDegrees,
        double zoomFactor,
        ScreenPictureViewportPlan plan)
    {
        // Match AddObjectPlaceholder's output sizing so objects whose anchor is in the range but
        // whose full rectangle lies beyond its edge are culled, while partially intersecting ones
        // remain visible. Rotation is used for the intersection bounds just as in the live grid.
        var rendered = new LayoutRect(
            left * zoomFactor,
            top * zoomFactor,
            Math.Max(24, width * zoomFactor),
            Math.Max(18, height * zoomFactor));
        return DrawingObjectViewportPlanner.ShouldDisplayObjectRect(
            rendered,
            rotationDegrees,
            plan.PixelWidth,
            plan.PixelHeight);
    }

    private static void AddObjectPlaceholder(
        Canvas overlay,
        double left,
        double top,
        double width,
        double height,
        string label,
        double zoomFactor,
        string automationId,
        DrawingObjectZOrderEntry? order = null,
        double rotationDegrees = 0)
    {
        width = Math.Max(24, width * zoomFactor);
        height = Math.Max(18, height * zoomFactor);
        var color = Color.FromRgb(120, 120, 120);
        var bounds = new Canvas
        {
            Width = width,
            Height = height,
            ClipToBounds = true,
            IsHitTestVisible = false,
        };
        if (Math.Abs(rotationDegrees % 360) > 0.0001)
        {
            bounds.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
            bounds.RenderTransform = new RotateTransform(rotationDegrees);
        }
        AutomationProperties.SetAutomationId(bounds, automationId);
        if (order is { } entry)
            bounds.Tag = entry;
        var placeholder = new Border
        {
            Width = width,
            Height = height,
            Background = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(color),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = label,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(89, 89, 89)),
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
                HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center,
                Margin = new Thickness(4),
            },
        };
        bounds.Children.Add(placeholder);
        bounds.Children.Add(new Line
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(width, height),
            Stroke = new SolidColorBrush(color),
            StrokeThickness = 1,
            IsHitTestVisible = false,
        });
        bounds.Children.Add(new Line
        {
            StartPoint = new Point(width, 0),
            EndPoint = new Point(0, height),
            Stroke = new SolidColorBrush(color),
            StrokeThickness = 1,
            IsHitTestVisible = false,
        });
        Canvas.SetLeft(bounds, left * zoomFactor);
        Canvas.SetTop(bounds, top * zoomFactor);
        overlay.Children.Add(bounds);
    }

    private static void AddObjectsInRecordedZOrder(
        Canvas overlay,
        Sheet sheet,
        IReadOnlyDictionary<DrawingObjectZOrderEntry, Control> objectVisuals)
    {
        foreach (var entry in DrawingObjectZOrder.GetNormalizedOrder(sheet))
        {
            if (objectVisuals.TryGetValue(entry, out var visual))
                overlay.Children.Add(visual);
        }
    }

    private static void AddObjectsOfKind(
        Canvas overlay,
        IReadOnlyDictionary<DrawingObjectZOrderEntry, Control> objectVisuals,
        params SelectionPaneObjectKind[] kinds)
    {
        foreach (var kind in kinds)
        {
            foreach (var (entry, visual) in objectVisuals)
            {
                if (entry.Kind == kind)
                    overlay.Children.Add(visual);
            }
        }
    }

    private Dictionary<Guid, Control> CreateScreenPictureChartVisuals(
        ViewportModel viewport,
        ScreenPictureViewportPlan plan,
        double zoomFactor)
    {
        var sheet = _session.ActiveSheet;
        var visuals = new Dictionary<Guid, Control>();
        if (sheet.Charts.Count == 0)
            return visuals;

        // Chart Left/Top are stored in sheet coordinates. The offscreen surface begins at the
        // selected range's top-left, so translate charts into that local frame before clipping.
        var originLeft = ScreenPictureChartOriginLeft(sheet, plan.Range);
        var originTop = ChartAnchorGeometry.SumRowPixels(sheet, 1, plan.Range.Start.Row - 1);
        var accessors = new Dictionary<(SheetId SheetId, bool IncludeHidden), ChartLayoutRequestBuilder.ChartCellValueAccessor>();

        foreach (var chart in sheet.Charts)
        {
            if (!chart.IsVisible || !ChartLayoutEngine.IsSupported(chart.Type))
                continue;

            var width = Math.Max(1, chart.Width);
            var height = Math.Max(1, chart.Height);
            var inset = Math.Min(28, Math.Min(width, height) / 4);
            var plotArea = new PlotRect(inset, inset, Math.Max(1, width - (2 * inset)), Math.Max(1, height - (2 * inset)));

            var sourceSheetId = chart.DataRange.Start.Sheet;
            var accessorKey = (sourceSheetId, chart.ShowDataInHiddenRowsAndColumns);
            if (!accessors.TryGetValue(accessorKey, out var accessor))
            {
                accessor = BuildChartSourceAccessor(
                    chart);
                accessors.Add(accessorKey, accessor);
            }

            var request = ChartLayoutRequestBuilder.TryBuild(chart, plotArea, accessor, ChartTextMeasurer,
                _session.Workbook.GetSheet(chart.DataRange.Start.Sheet), ChartSeriesNameResolver.Create(_session.Workbook, chart), FreeX.App.Services.ChartSeriesValueResolver.Create(_session.Workbook, chart));
            if (request is null)
                continue;
            request = ChartErrorBarRangeResolver.Apply(_session.Workbook, request, _session.ActiveSheet.Id);
            request = ChartRangeDataLabelResolver.Apply(_session.Workbook, request, _session.ActiveSheet.Id);

            try
            {
                var chartCanvas = AvaloniaChartVisualFactory.Render(
                    chart,
                    request,
                    _session.Workbook.Theme,
                    width,
                    height).Canvas;
                Control visual = zoomFactor == 1 ? chartCanvas : new Viewbox
                {
                    Width = width * zoomFactor,
                    Height = height * zoomFactor,
                    Stretch = Stretch.Fill,
                    Child = chartCanvas,
                    IsHitTestVisible = false
                };
                AutomationProperties.SetAutomationId(visual, $"ScreenPictureChart{chart.Id:N}");
                Canvas.SetLeft(visual, (chart.Left - originLeft) * zoomFactor);
                Canvas.SetTop(visual, (chart.Top - originTop) * zoomFactor);
                visuals[chart.Id] = visual;
            }
            catch (NotSupportedException)
            {
                // Unsupported chart layouts are omitted consistently with the live Avalonia grid.
            }
        }

        return visuals;
    }

    private double ScreenPictureChartOriginLeft(Sheet sheet, GridRange range) =>
        ChartAnchorGeometry.SumColumnPixels(sheet, 1, range.Start.Col - 1) * (_session.IsShowingFormulas ? 2 : 1);

    private void AddScreenPictureSlicerTimelineVisuals(Canvas overlay, ViewportModel viewport, double zoomFactor)
    {
        var workbook = _session.Workbook;
        var sourceSession = new SlicerTimelineSourceSession(workbook);
        var nativeFilters = SlicerTimelinePanePlanner.GetNativeVisualFilters(workbook, _session.ActiveSheet);

        foreach (var slicer in nativeFilters.Slicers)
        {
            if (slicer.DrawingAnchor is not { } anchor ||
                !TryResolveScreenPictureAnchorBounds(viewport, anchor, zoomFactor, wholeCells: false,
                    minimumWidth: 80 * zoomFactor, minimumHeight: 44 * zoomFactor, out var bounds))
            {
                continue;
            }

            var availableItems = sourceSession.ReadSlicerSourceItems(slicer);
            var layout = SlicerLayoutBuilder.BuildFull(slicer, availableItems, ToModelBounds(bounds, zoomFactor));
            var visual = CreateSlicerVisual(slicer, layout, availableItems, bounds.Width, bounds.Height, zoomFactor, interactive: false);
            visual.IsHitTestVisible = false;
            Canvas.SetLeft(visual, bounds.Left);
            Canvas.SetTop(visual, bounds.Top);
            overlay.Children.Add(visual);
        }

        foreach (var timeline in nativeFilters.Timelines)
        {
            if (timeline.DrawingAnchor is not { } anchor ||
                !TryResolveScreenPictureAnchorBounds(viewport, anchor, zoomFactor, wholeCells: false,
                    minimumWidth: 80 * zoomFactor, minimumHeight: 44 * zoomFactor, out var bounds))
            {
                continue;
            }

            var granularity = sourceSession.ResolveTimelineGranularity(timeline);
            var layout = TimelineLayoutBuilder.Build(timeline, ToModelBounds(bounds, zoomFactor), granularity, scrollable: true);
            var visual = CreateTimelineVisual(timeline, layout, bounds.Width, bounds.Height, zoomFactor, interactive: false);
            visual.IsHitTestVisible = false;
            Canvas.SetLeft(visual, bounds.Left);
            Canvas.SetTop(visual, bounds.Top);
            overlay.Children.Add(visual);
        }
    }

    private void AddScreenPictureOleObjectVisuals(
        IDictionary<DrawingObjectZOrderEntry, Control> visuals,
        ViewportModel viewport,
        double zoomFactor,
        ICollection<IDisposable> ownedResources)
    {
        foreach (var oleObject in _session.ActiveSheet.OleObjects)
        {
            if (!oleObject.IsVisible)
                continue;
            if (!OleObjectPreviewPlanner.TryCreateAnchorRange(oleObject, out var anchor) || anchor is null ||
                !TryResolveScreenPictureAnchorBounds(viewport, anchor, zoomFactor, wholeCells: false,
                    minimumWidth: 1, minimumHeight: 1, out var bounds))
            {
                continue;
            }

            var visual = new OleObjectPreviewVisual(OleObjectPreviewPlanner.GetPlan(oleObject))
            {
                Width = Math.Max(1, bounds.Width),
                Height = Math.Max(1, bounds.Height),
                IsHitTestVisible = false,
            };
            ownedResources.Add(visual);
            Canvas.SetLeft(visual, bounds.Left);
            Canvas.SetTop(visual, bounds.Top);
            visuals[new DrawingObjectZOrderEntry(SelectionPaneObjectKind.OleObject, oleObject.Id)] = visual;
        }
    }

    // Screen-picture viewports deliberately exclude frozen and split panes. Use the same
    // anchor projection as the live worksheet so Show Formulas and whole-cell anchors agree.
    private bool TryResolveScreenPictureAnchorBounds(
        ViewportModel viewport,
        DrawingAnchorRange anchor,
        double zoomFactor,
        bool wholeCells,
        double minimumWidth,
        double minimumHeight,
        out (double Left, double Top, double Width, double Height) bounds)
    {
        var projected = ResolveDrawingPaneBounds(_session.ActiveSheet, viewport, anchor, showHeadings: false,
            zoomFactor, wholeCells, minimumWidth, minimumHeight, showFormulas: _session.IsShowingFormulas);
        bounds = projected.Count > 0 ? projected[0].Bounds : default;
        return projected.Count > 0;
    }

    private void AddScreenPictureFormControlVisuals(Canvas overlay, ViewportModel viewport, double zoomFactor)
    {
        FreeX.Core.Commands.FormControlInteractionService.SyncControlsFromLinkedCells(_session.ActiveSheet, _session.Workbook);
        FreeX.Core.Commands.FormControlListResolver.PopulateSelectedText(_session.ActiveSheet, _session.Workbook);
        foreach (var control in _session.ActiveSheet.FormControls)
        {
            if (!FormControlRenderPlanner.IsRenderable(control.Kind) ||
                !FormControlRenderPlanner.TryCreateAnchorRange(control, out var anchor) || anchor is null ||
                !TryResolveScreenPictureAnchorBounds(viewport, anchor, zoomFactor, wholeCells: control.AnchorOffsets is null,
                    minimumWidth: 1, minimumHeight: 1, out var bounds))
            {
                continue;
            }

            // A null callback paints the current control state without turning the screenshot
            // visual into a second interactive control or mutating linked cells.
            var visual = new FormControlVisual(control, zoomFactor, clickCallback: null,
                listItems: CreateFormControlListItems(control, _session.ActiveSheet))
            {
                Width = Math.Max(1, bounds.Width),
                Height = Math.Max(1, bounds.Height),
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(visual, bounds.Left);
            Canvas.SetTop(visual, bounds.Top);
            overlay.Children.Add(visual);
        }
    }
}
