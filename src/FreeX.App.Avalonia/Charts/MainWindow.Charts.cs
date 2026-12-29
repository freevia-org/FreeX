using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.App.Services;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.App.Presentation.DrawingInteraction;
using FreeX.Core.Calc;
using FreeX.Core.Model;

using AvaloniaGrid = Avalonia.Controls.Grid;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private static readonly AvaloniaTextMeasurer ChartTextMeasurer = new();

    /// <summary>
    /// Adds chart visuals for the active sheet's <see cref="ChartModel"/>s to the drawing-object
    /// overlay. Charts are not projected into <see cref="ViewportModel.DrawingObjects"/> by the
    /// viewport service, so they are resolved here directly from the sheet, laid out by the portable
    /// <see cref="ChartLayoutEngine"/>, painted by <see cref="AvaloniaChartRenderer"/>, and made
    /// selectable like other drawing objects.
    /// </summary>
    private void AddChartOverlays(Canvas overlay, ViewportModel viewport)
    {
        var sheet = _session.ActiveSheet;
        if (sheet.Charts.Count == 0)
            return;

        var showHeadings = _session.IsShowingHeadings;
        var zoomFactor = GetActiveZoomFactor();
        var accessors = new Dictionary<(SheetId SheetId, bool IncludeHidden), ChartLayoutRequestBuilder.ChartCellValueAccessor>();
        var headerLeft = showHeadings ? GetRowHeaderWidth(viewport, zoomFactor) : 0;
        var headerTop = showHeadings ? GetColumnHeaderHeight(viewport, zoomFactor) : 0;
        var (scrollLeft, scrollTop) = GetChartScrollOffset(sheet);

        foreach (var chart in sheet.Charts)
        {
            if (!chart.IsVisible || !ChartLayoutEngine.IsSupported(chart.Type))
                continue;

            var chartWidth = Math.Max(1, chart.Width);
            var chartHeight = Math.Max(1, chart.Height);
            var width = chartWidth * zoomFactor;
            var height = chartHeight * zoomFactor;

            // The chart's on-sheet pixel box maps into a local canvas (origin 0,0). Inset the plot
            // area so axis tick labels and the title have room inside the box.
            var inset = Math.Min(28, Math.Min(chartWidth, chartHeight) / 4);
            var plotArea = new PlotRect(inset, inset, Math.Max(1, chartWidth - (2 * inset)), Math.Max(1, chartHeight - (2 * inset)));

            var sourceSheetId = chart.DataRange.Start.Sheet;
            var accessorKey = (sourceSheetId, chart.ShowDataInHiddenRowsAndColumns);
            if (!accessors.TryGetValue(accessorKey, out var accessor))
            {
                accessor = BuildChartSourceAccessor(
                    chart);
                accessors.Add(accessorKey, accessor);
            }

            var request = ChartLayoutRequestBuilder.TryBuild(chart, plotArea, accessor, ChartTextMeasurer,
                _session.Workbook.GetSheet(chart.DataRange.Start.Sheet),
                FreeX.App.Services.ChartSeriesNameResolver.Create(_session.Workbook, chart), FreeX.App.Services.ChartSeriesValueResolver.Create(_session.Workbook, chart));
            if (request is null)
                continue;

            request = FreeX.App.Services.ChartErrorBarRangeResolver.Apply(_session.Workbook, request, _session.ActiveSheet.Id);
            request = FreeX.App.Services.ChartRangeDataLabelResolver.Apply(_session.Workbook, request, _session.ActiveSheet.Id);

            var availableWidth = Math.Max(0, (overlay.Width - headerLeft) / zoomFactor);
            var availableHeight = Math.Max(0, (overlay.Height - headerTop) / zoomFactor);
            var horizontalBands = ChartPaneBands(scrollLeft.Body, scrollLeft.PinnedBand, availableWidth);
            var verticalBands = ChartPaneBands(scrollTop.Body, scrollTop.PinnedBand, availableHeight);
            foreach (var horizontal in horizontalBands)
            foreach (var vertical in verticalBands)
            {
                var left = chart.Left - horizontal.Shift;
                var top = chart.Top - vertical.Shift;
                if (left + chartWidth <= horizontal.Start || left >= horizontal.Start + horizontal.Extent ||
                    top + chartHeight <= vertical.Start || top >= vertical.Start + vertical.Extent)
                    continue;

                Control visual;
                ChartLayout layout;
                try
                {
                    var rendered = AvaloniaChartVisualFactory.Render(chart, request, _session.Workbook.Theme, chartWidth, chartHeight);
                    layout = rendered.Layout;
                    visual = rendered.Canvas;
                }
                catch (NotSupportedException)
                {
                    break;
                }

                var container = ReferenceEquals(chart, request.Chart)
                    ? CreateSelectableChartContainer(chart, layout, visual, width, height, request.SourcePointIndexes)
                    : CreateSelectableChartContainerCore(chart, layout, visual, width, height, request.SourcePointIndexes, false, request.Chart);
                Canvas.SetLeft(container, headerLeft + left * zoomFactor);
                Canvas.SetTop(container, headerTop + top * zoomFactor);
                var clip = scrollLeft.PinnedBand > 0 || scrollTop.PinnedBand > 0
                    ? new DrawingPaneClip(horizontal.Start, vertical.Start, horizontal.Extent, vertical.Extent)
                    : null;
                var layer = GetDrawingPaneLayer(overlay, viewport, clip, showHeadings, zoomFactor);
                (layer == overlay ? (Control)container : layer).Tag =
                    new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Chart, chart.Id);
                layer.Children.Add(container);
            }
        }
    }

    private static IReadOnlyList<(double Start, double Extent, double Shift)> ChartPaneBands(
        double bodyShift, double pinnedSize, double available)
    {
        var pinned = Math.Clamp(pinnedSize, 0, available);
        if (pinned == 0)
            return [(0, available, bodyShift)];
        if (pinned >= available)
            return [(0, pinned, 0)];
        return [(0, pinned, 0), (pinned, available - pinned, bodyShift)];
    }

    private ((double Body, double PinnedBand) Horizontal, (double Body, double PinnedBand) Vertical)
        GetChartScrollOffset(Sheet sheet)
    {
        var origin = _session.ViewportOrigin;
        var frozenCols = _session.GetEffectiveFrozenCols();
        var frozenRows = _session.GetEffectiveFrozenRows();
        var splitColumn = _session.GetEffectiveSplitCol();
        var splitRow = _session.GetEffectiveSplitRow();
        var pinnedCols = splitColumn is { } splitCol
            ? splitCol > 0 ? splitCol - 1 : 0
            : frozenCols;
        var pinnedRows = splitRow is { } splitRowIndex
            ? splitRowIndex > 0 ? splitRowIndex - 1 : 0
            : frozenRows;
        var horizontal = (
            Body: SumChartColumnPixels(sheet, pinnedCols + 1, origin.LeftCol > pinnedCols
                ? origin.LeftCol - pinnedCols - 1
                : 0),
            PinnedBand: SumChartColumnPixels(sheet, 1, pinnedCols));
        var vertical = (
            Body: SumChartRowPixels(sheet, pinnedRows + 1, origin.TopRow > pinnedRows
                ? origin.TopRow - pinnedRows - 1
                : 0),
            PinnedBand: SumChartRowPixels(sheet, 1, pinnedRows));
        return (horizontal, vertical);
    }

    private static double SumChartColumnPixels(Sheet sheet, uint firstColumn, uint count)
    {
        double width = 0;
        for (var offset = 0u; offset < count; offset++)
        {
            var column = firstColumn + offset;
            if (!sheet.IsColEffectivelyHidden(column))
                width += ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(column, sheet.DefaultColumnWidth));
        }

        return width;
    }

    private static double SumChartRowPixels(Sheet sheet, uint firstRow, uint count)
    {
        if (count == 0)
            return 0;

        var lastRow = (ulong)firstRow + count - 1;
        var height = count * sheet.DefaultRowHeight;
        foreach (var (row, customHeight) in sheet.RowHeights)
        {
            if (row >= firstRow && row <= lastRow)
                height += customHeight - sheet.DefaultRowHeight;
        }

        if (sheet.HiddenRows.Count + sheet.FilterHiddenRows.Count + sheet.GroupHiddenRows.Count > 0)
        {
            var hiddenRows = new HashSet<uint>(sheet.HiddenRows);
            hiddenRows.UnionWith(sheet.FilterHiddenRows);
            hiddenRows.UnionWith(sheet.GroupHiddenRows);
            foreach (var row in hiddenRows)
            {
                if (row >= firstRow && row <= lastRow)
                    height -= sheet.RowHeights.GetValueOrDefault(row, sheet.DefaultRowHeight);
            }
        }

        return height;
    }

    private ChartLayoutRequestBuilder.ChartCellValueAccessor BuildChartSourceAccessor(
        ChartModel chart)
    {
        // Read the chart's own source directly instead of using the viewport's de-duplicated,
        // sample-limited ChartDataCells union. This keeps hidden-row/column behavior chart-specific,
        // preserves hidden merged-anchor values for charts that include hidden data, and supports
        // complete off-screen ranges and spilled formula results.
        var readCell = ViewportService.CreateChartDataCellReader(_session.Workbook, chart, includeHiddenCells: true);
        return (uint row, uint column, out ScalarValue? rawValue, out double value, out string displayText) =>
        {
            (rawValue, displayText) = readCell(row, column);
            return ChartRenderPolicyPlanner.TryGetNumericValue(rawValue, displayText, out value);
        };
    }

    private Control CreateSelectableChartContainer(
        ChartModel chart, ChartLayout layout, Control visual, double width, double height,
        IReadOnlyList<int>? sourcePointIndexes) =>
        CreateSelectableChartContainerCore(chart, layout, visual, width, height, sourcePointIndexes, false, chart);

    private Control CreateSelectableChartContainerCore(
        ChartModel chart,
        ChartLayout layout,
        Control visual,
        double width,
        double height,
        IReadOnlyList<int>? sourcePointIndexes,
        bool isChartsheet,
        ChartModel displayChart)
    {
        var selected = IsSelectedChart(chart);
        var pointLegend = ChartTypeSupport.IsPieFamily(chart.Type);
        var chartWidth = Math.Max(1, isChartsheet ? width : chart.Width);
        var chartHeight = Math.Max(1, isChartsheet ? height : chart.Height);
        var scale = width / chartWidth;
        var elementMap = ChartElementMapPlanner.Plan(displayChart, layout, chartWidth, chartHeight, ChartTextMeasurer, individualDataLabels: true, individualTrendlines: true)
            .WithSourcePointIndexes(sourcePointIndexes, pointLegend);
        var selectedElement = GetSelectedChartElement(chart);
        _lastChartElementMaps[chart.Id] = elementMap;
        if (selectedElement is { } staleCheck && !elementMap.Contains(staleCheck))
        {
            // The element no longer exists (e.g. it was just deleted or undone away): fall back to
            // the whole-chart selection handles, like the WPF grid does.
            _selectedChartElement = null;
            _selectedChartElementSeriesName = null;
            selectedElement = null;
        }
        var container = new AvaloniaGrid
        {
            Width = Math.Max(1, width),
            Height = Math.Max(1, height),
            Background = Brushes.Transparent,
            ClipToBounds = false,
            Cursor = Cursor.Default,
            Focusable = true,
        };

        AutomationProperties.SetAutomationId(container, $"Chart{chart.Id:N}");
        AutomationProperties.SetName(container, UiText.Format("Chart_AutomationNameFormat", ChartDisplayName(chart)));
        AutomationProperties.SetHelpText(container, UiText.Get("ChartLoc_SelectChartHelpText"));
        AutomationProperties.SetItemStatus(
            container,
            UiText.Get(selected ? "Automation_Selected" : "Automation_NotSelected"));

        // WPF shows a move cursor over a chart body and directional resize cursors over the
        // selected chart's handles. Keep the hover affordance driven by the same portable hit-test
        // used by TryBeginChartDrag so Linux never advertises a different interaction than a press
        // can actually start.
        container.PointerMoved += (_, args) =>
        {
            var point = args.GetCurrentPoint(container).Position;
            var kind = isChartsheet ? ObjectDragKind.None : ResolveChartHoverDragKind(
                selected,
                new LayoutPoint(point.X, point.Y),
                width,
                height);
            container.Cursor = kind == ObjectDragKind.None
                ? Cursor.Default
                : DrawingObjectDragCursor(kind);
        };
        container.PointerExited += (_, _) => container.Cursor = Cursor.Default;

        container.PointerPressed += (_, args) =>
        {
            var point = args.GetCurrentPoint(container);
            var local = point.Position;
            var localPoint = ToChartPoint(local, scale);
            var hit = elementMap.ResolveClick(localPoint, selectedElement) ?? ChartElementRef.ChartArea;
            if (point.Properties.IsRightButtonPressed)
            {
                // Right-click selects the element under the cursor (Excel parity), then opens the
                // per-target Chart context menu.
                HandleChartPointerContext(chart, container, args, hit, elementMap);
                return;
            }

            if (point.Properties.IsLeftButtonPressed)
            {
                if (HasHyperlinkActivationModifier(args.KeyModifiers) && !args.KeyModifiers.HasFlag(KeyModifiers.Shift) &&
                    chart.Hyperlink is { } link &&
                    HyperlinkNavigationPlanner.TryCreateDrawingObjectPlan(link, _session.CurrentFilePath, out var linkPlan))
                {
                    args.Handled = true;
                    RunGuarded(() => OpenDrawingHyperlinkAsync(link));
                    return;
                }

                // A resize handle or a press on the chart area of the already-selected chart begins a
                // move/resize drag; a press on any inner element (title, legend, axis, series...)
                // selects that element instead, like Excel.
                // A press on a grip of the selected plot area resizes it.
                if (selected && selectedElement is { } plotElement && ChartElementDragPlanner.CanResize(plotElement, allowLegendResize: true) &&
                    ChartElementDragPlanner.HitTestHandle(elementMap, plotElement, localPoint, allowLegendResize: true) is var plotGrip and not ChartResizeHandle.None &&
                    args.ClickCount < 2 &&
                    TryBeginChartElementDrag(chart, elementMap, plotElement, localPoint, args, plotGrip, scale))
                {
                    args.Handled = true;
                    return;
                }

                var handle = ResolveChartHoverDragKind(selected, new LayoutPoint(local.X, local.Y), width, height);
                var isResizeHandle = handle is not (ObjectDragKind.None or ObjectDragKind.Move or ObjectDragKind.Rotate);
                if (!isChartsheet && selected && (isResizeHandle || hit.IsChartArea) && TryBeginChartDrag(chart, container, args))
                {
                    _selectedChartElement = null;
                    return;
                }

                if (args.ClickCount >= 2 && selected && selectedElement is { } current &&
                    elementMap.IsDoubleClickOnSelection(localPoint, current))
                {
                    ShowChartFormatPane(chart, current);
                    args.Handled = true;
                    return;
                }

                // Selection rebuilds the chart visual. Capture the pointer after that rebuild.
                if (!selected || (hit.IsChartArea ? selectedElement is not null : selectedElement != hit))
                    SelectChartElement(chart, hit, elementMap);

                // Pressing on a draggable element and moving repositions it; a plain click never moves.
                if (args.ClickCount < 2)
                    TryBeginChartElementDrag(chart, elementMap, hit, localPoint, args, ChartResizeHandle.None, scale);

                args.Handled = true;
            }
        };
        container.KeyDown += (_, args) =>
        {
            if (args.Key is Key.Enter or Key.Space)
            {
                SelectChart(chart);
                args.Handled = true;
            }
        };

        if (selected && !isChartsheet)
            WireChartDragMoveRelease(chart, container);

        container.Children.Add(ScaleChartVisual(visual, width, height, scale));
        if (BuildWaterfallPointContextOverlay(chart, layout) is { } pointOverlay)
        {
            pointOverlay.Width = chartWidth;
            pointOverlay.Height = chartHeight;
            container.Children.Add(ScaleChartVisual(pointOverlay, width, height, scale, interactive: true));
        }
        if (BuildPivotChartFieldButtonOverlay(chart) is { } fieldButtons)
            container.Children.Add(fieldButtons);
        if (selected && selectedElement is { } innerElement)
            container.Children.Add(ScaleChartVisual(CreateChartElementHighlight(elementMap, innerElement), width, height, scale));
        else if (selected && !isChartsheet)
            container.Children.Add(CreateChartSelectionAdorner(width, height));

        return container;
    }

    internal static LayoutPoint ToChartPoint(global::Avalonia.Point point, double scale) =>
        new(point.X / scale, point.Y / scale);

    private static Control ScaleChartVisual(Control visual, double width, double height, double scale, bool interactive = false)
    {
        if (Math.Abs(scale - 1) < 0.0001)
            return visual;

        return new Viewbox
        {
            Width = width,
            Height = height,
            Stretch = Stretch.Fill,
            IsHitTestVisible = interactive,
            Child = visual,
        };
    }

    internal static ObjectDragKind ResolveChartHoverDragKind(
        bool selected,
        LayoutPoint position,
        double width,
        double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
            return ObjectDragKind.None;

        if (!selected)
            return ObjectDragKind.Move;

        return ObjectDragPlanner.HitTestHandle(
            position,
            new LayoutRect(0, 0, width, height),
            ChartHandleSize,
            DrawingObjectHandleHitPadding);
    }

    private void SelectChart(ChartModel chart) => SelectChartWithElement(chart, null, null);

    private void SelectChartWithElement(ChartModel chart, ChartElementRef? element, string? status)
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        _selectedDrawingObjectKind = SelectionPaneObjectKind.Chart;
        _selectedDrawingObjectId = chart.Id;
        _selectedChartElementChartId = chart.Id;
        _selectedChartElement = element is { IsChartArea: false } ? element : null;
        _ribbonContextSource.OnDrawingObjectSelected(SelectionPaneObjectKind.Chart);
        RefreshTableContextualTab();
        RefreshPivotContextualTab();
        RefreshShell(status ?? UiText.Format("ChartLoc_SelectedChart", ChartDisplayName(chart)));
    }

    private bool IsSelectedChart(ChartModel chart) =>
        _selectedDrawingObjectKind == SelectionPaneObjectKind.Chart &&
        _selectedDrawingObjectId == chart.Id;

    private static string ChartDisplayName(ChartModel chart) =>
        !string.IsNullOrWhiteSpace(chart.Name) ? chart.Name!
        : !string.IsNullOrWhiteSpace(chart.Title) ? chart.Title!
        : "Chart";

    /// <summary>
    /// Inserts a chart of <paramref name="chartType"/> over the current selection through the shared
    /// session command path, reusing the Core <see cref="FreeX.Core.Commands.AddChartCommand"/> the
    /// chart overlay paints from <c>ActiveSheet.Charts</c>. The selection is the chart's data range; the
    /// chart lands at the factory's default on-sheet position. Surfaces the Core guard message (e.g.
    /// "must include at least one data series") on failure rather than silently no-opping.
    /// </summary>
    /// <param name="lineGrouping">For a line chart: Excel's Line / Stacked Line / 100% Stacked Line subtype.</param>
    /// <param name="lineMarkers">For a line chart: true for the "with Markers" subtype.</param>
    private void InsertChartFromSelection(
        ChartType chartType,
        ChartLineGrouping lineGrouping = ChartLineGrouping.Standard,
        bool lineMarkers = false,
        StockChartSubtype? stockSubtype = null)
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        var range = _session.SelectedRange;
        var (viewportHeight, viewportWidth) = GetCurrentSheetViewportSize();
        var command = ChartCommandWorkflowPlanner.CreateEmbeddedChartPlan(
            _session.ActiveSheet,
            range,
            chartType,
            new ChartInsertionViewport(_session.Viewport, viewportWidth, viewportHeight),
            title: null).Command;
        if (lineGrouping != ChartLineGrouping.Standard || lineMarkers)
            command.WithLineSubtype(lineGrouping, lineMarkers);
        if (stockSubtype is { } stock)
            command.WithStockSubtype(stock);
        var result = _session.ExecuteReviewCommand(command);
        if (!result.Success)
        {
            RefreshShell(result.ErrorMessage ?? UiText.Get("ChartLoc_InsertChartFailed"));
            return;
        }

        SelectInsertedChart(command.ChartId);
        RefreshShell(UiText.Format("ChartLoc_InsertedChartFrom", chartType, FormatCellReference(range.Start)));
    }

    private void SelectInsertedChart(Guid chartId)
    {
        ClearSelectedDrawingObject();
        _selectedDrawingObjectKind = SelectionPaneObjectKind.Chart;
        _selectedDrawingObjectId = chartId;
        _selectedChartElementChartId = chartId;
        _ribbonContextSource.OnDrawingObjectSelected(SelectionPaneObjectKind.Chart);
        RefreshTableContextualTab();
        RefreshPivotContextualTab();
    }

    private void SelectRibbonInsertedChart(Guid chartId) =>
        // The ribbon menu's close and focus events run after the command and clear the drawing selection.
        Dispatcher.UIThread.Post(() =>
        {
            if (_session.ActiveSheet.Charts.All(chart => chart.Id != chartId))
                return;

            SelectInsertedChart(chartId);
            RefreshShell(UiText.Get("MainLoc_Ready"));
        }, DispatcherPriority.Background);

}
