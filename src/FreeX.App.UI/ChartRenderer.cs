using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;
using OxyPlot.Wpf;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.UI;

/// <summary>Renders a ChartModel into a WPF ImageSource for use in DrawingContext.</summary>
public static partial class ChartRenderer
{
    private const string SecondaryYAxisKey = "SecondaryY";

    public static ImageSource? Render(ChartModel chart, ViewportModel viewport) =>
        Render(chart, viewport, WorkbookTheme.Office);

    public static ImageSource? Render(ChartModel chart, ViewportModel viewport, WorkbookTheme? theme)
        => Render(chart, viewport, theme, renderScale: 1.0);

    public static ImageSource? Render(ChartModel chart, ViewportModel viewport, WorkbookTheme? theme, double renderScale)
    {
        var resolvedTheme = theme ?? WorkbookTheme.Office;
        var model = BuildPlotModel(chart, viewport, resolvedTheme);
        if (model == null) return null;

        renderScale = NormalizeRenderScale(renderScale);
        // OxyPlot lays the model out in device-independent units (bitmap pixels / (Resolution / 96)),
        // so a Resolution of 96 * renderScale renders the identical chart-pixel layout (fonts, line
        // widths, padding) with renderScale times the pixels instead of a 1x layout in a bigger canvas.
        ApplyManualLayouts(model, chart, 1.0);
        var exporter = CreateExporter(chart, renderScale);

        BitmapSource? bitmap;
        try
        {
            bitmap = ExportPlotModelBitmap(model, exporter);
        }
        catch (Exception ex)
        {
            // The plot model is built from workbook data, so an edge case in it (non-finite axis
            // bounds from a log axis over non-positive values, a degenerate series) can throw inside
            // OxyPlot's exporter. This runs from the grid's render pass on every paint, so letting it
            // escape would crash the app repeatedly. Report once, then drop just this chart's image.
            GridRenderFaultReporter.Report(ex, "chart_render");
            return null;
        }
        // The export worker did not finish in time (see ExportPlotModelBitmap): draw the direct
        // fallback rather than leave the chart blank.
        if (bitmap is null)
            return RenderDirectFallback(chart, viewport, resolvedTheme, renderScale);
        if (IsVisiblyBlank(bitmap) &&
            RenderDirectFallback(chart, viewport, resolvedTheme, renderScale) is { } fallback)
        {
            return fallback;
        }

        return bitmap;
    }

    internal static readonly TimeSpan ExportTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Exports the plot through OxyPlot's <see cref="PngExporter"/> on a short-lived STA worker thread.
    /// <see cref="PngExporter"/> lays out and rasterizes a throw-away WPF <c>Canvas</c>; when it runs
    /// re-entrantly inside the UI thread's own render pass (the grid draws charts from
    /// <c>OnRender</c>) the nested layout/render is a no-op and the export comes back blank, which
    /// used to push every grid chart onto the simplified direct fallback (no trendlines, error
    /// bars or bubbles). A thread with its own dispatcher is never inside a render pass. The returned
    /// bitmap is frozen, so it is safe to hand back to the caller's thread.
    /// <para>The wait is bounded. An unbounded Join here hung the app ("Not Responding") during an
    /// Excel side-by-side run: the UI thread sat in this Join inside OnRender while a SharpVectors
    /// cache-cleanup timer thread waited in Dispatcher.Invoke for the same UI thread, and the export
    /// never completed. Since the UI thread cannot service anything while it waits here, after <see cref="ExportTimeout"/> this returns null and the caller draws the direct
    /// fallback. The abandoned background worker finishes once the UI thread is free again.</para>
    /// </summary>
    internal static BitmapSource? ExportPlotModelBitmap(PlotModel model, PngExporter exporter)
    {
        BitmapSource? result = null;
        Exception? failure = null;
        var worker = new System.Threading.Thread(() =>
        {
            try
            {
                using var stream = new System.IO.MemoryStream();
                exporter.Export(model, stream);
                stream.Position = 0;

                var decoded = new BitmapImage();
                decoded.BeginInit();
                decoded.StreamSource = stream;
                decoded.CacheOption = BitmapCacheOption.OnLoad;
                decoded.EndInit();
                decoded.Freeze();
                result = decoded;
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        })
        {
            IsBackground = true,
            Name = "FreeX chart export",
        };
        worker.SetApartmentState(System.Threading.ApartmentState.STA);
        worker.Start();
        if (!worker.Join(ExportTimeout))
            return null;
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        return result!;
    }

    internal static PngExporter CreateExporter(ChartModel chart, double normalizedScale) =>
        new()
        {
            Width = Math.Max(1, (int)Math.Ceiling(chart.Width * normalizedScale)),
            Height = Math.Max(1, (int)Math.Ceiling(chart.Height * normalizedScale)),
            Resolution = 96.0 * normalizedScale,
        };

    private static double NormalizeRenderScale(double renderScale)
    {
        if (!double.IsFinite(renderScale))
            return 2.0;

        renderScale = Math.Clamp(renderScale, 0.25, 4.0);
        return Math.Clamp(Math.Max(2.0, Math.Ceiling(renderScale)), 2.0, 4.0);
    }

    internal static PlotModel? BuildPlotModel(ChartModel chart, ViewportModel viewport) =>
        BuildPlotModel(chart, viewport, WorkbookTheme.Office);

    /// <summary>
    /// True when the pie/doughnut slice at <paramref name="sliceIndex"/> (series 0 -- the only
    /// series a pie ever plots) should render exploded. Honors BOTH the legacy scalar
    /// <see cref="ChartModel.ExplodedSliceIndex"/> (single-slice explosion) AND every entry in
    /// <see cref="ChartModel.ExplodedSlices"/> (per-point <c>&lt;c:dPt&gt;/&lt;c:explosion&gt;</c>
    /// overrides), so a chart where several slices are individually exploded renders ALL of them
    /// exploded rather than collapsing to just the first.
    /// </summary>
    private static bool IsPieSliceExploded(ChartModel chart, int sliceIndex) =>
        ChartRenderPolicyPlanner.IsPieSliceExploded(chart, 0, sliceIndex);

    internal static PlotModel? BuildPlotModel(ChartModel chart, ViewportModel viewport, WorkbookTheme theme)
    {
        if (!ChartTypeSupport.IsRenderable(chart.Type))
            return null;

        var resolvedCells = ChartViewportCellAccessorBuilder.Resolve(
            viewport,
            chart.DataRange.Start.Sheet,
            chart.DataRange);
        var dataPlan = ChartLayoutRequestBuilder.TryResolveData(
            chart,
            ChartViewportCellAccessorBuilder.BuildValueAccessor(resolvedCells));
        var cellLookup = BuildChartCellLookup(resolvedCells);

        uint startRow = chart.DataRange.Start.Row;
        uint endRow   = chart.DataRange.End.Row;
        uint startCol = chart.DataRange.Start.Col;
        uint endCol   = chart.DataRange.End.Col;
        var usesEmbeddedData = chart.EmbeddedSeriesData is { Count: > 0 } && dataPlan is not null;
        if (chart.SeriesInRows && !usesEmbeddedData)
            (cellLookup, endRow, endCol) = TransposeChartCellLookup(cellLookup, startRow, startCol, endRow, endCol);

        uint dataStartRow = chart.FirstRowIsHeader ? startRow + 1 : startRow;
        uint dataStartCol = chart.FirstColIsCategories ? startCol + 1 : startCol;

        // R113-render-chart-embedded-fallback-all-types: r110-r112 taught the *readers* to fall back
        // to a series' embedded <c:numCache>/<c:strCache> (or chartEx <cx:lvl>/<cx:pt>) cache when its
        // formula is an unresolvable named range or an unreachable cross-sheet reference, and r112
        // fixed ChartTypeSupport's series/point counts to consult that cache too -- but this renderer
        // still iterated the (now correctly empty) live cellLookup directly for every chart type
        // except Column/Bar (see the old BuildPlotModelFromEmbeddedData, which implemented only
        // those two), so every other type still drew blank. Rather than adding a type-specific
        // "if embedded, do X" branch to each of the ~20 chart-type code paths below (exactly the
        // pattern that let this bug hide for three rounds), synthesize an ordinary cellLookup +
        // row/column bounds from the embedded data ONCE here, before any type-specific code runs.
        // Every branch after this point -- the inline Column/Bar/Area/Line/Scatter loop, the
        // Pie/Doughnut block, and every extracted BuildXxxModel helper (Stacked*/Radar/Stock/
        // Surface/Waterfall/Histogram/Pareto/BoxAndWhisker/Treemap/Sunburst/Funnel/Bubble) --
        // consumes cellLookup/dataStartRow/endRow/dataStartCol/endCol/startRow exactly the same way
        // whether the cells are live or synthesized from the shared data plan. Embedded cache data
        // is authoritative when present, matching ChartLayoutRequestBuilder and the Avalonia host.
        if (usesEmbeddedData)
        {
            (cellLookup, startRow, dataStartRow, endRow, startCol, dataStartCol, endCol) =
                BuildEmbeddedCellLookup(chart, dataPlan!);
        }

        var dataPointCapacity = GetDataPointCapacity(dataStartRow, endRow);
        var categories = dataPlan?.Categories.ToList() ?? new List<string>(chart.FirstColIsCategories ? dataPointCapacity : 0);
        if (dataPlan is null && chart.FirstColIsCategories)
            for (uint r = dataStartRow; r <= endRow; r++)
                categories.Add(cellLookup.TryGetValue((r, startCol), out var c) ? FormatCategoryLabel(chart, c) : "");

        var model = new PlotModel { Title = chart.Title };
        model.DefaultColors = BuildExcelSeriesPalette(theme);
        ApplyTitleStyle(model, chart, theme);
        ApplyAreaStyle(model, chart, theme);
        ConfigureLegend(model, chart, theme);
        AddPivotChartFieldButtons(model, chart);
        var pointDataLabelFormats = ShouldUseAnnotationLabels(chart)
            ? new ChartPointDataLabelFormatLookup(chart.PointDataLabelFormats)
            : default;

        if (ChartTypeSupport.IsOfPie(chart.Type))
        {
            var ofPieSeriesName = chart.FirstRowIsHeader && cellLookup.TryGetValue((startRow, dataStartCol), out var ofPieHeader)
                ? ofPieHeader.DisplayText
                : "Series 1";
            var ofPiePoints = new List<OfPiePoint>(dataPointCapacity);
            for (uint r = dataStartRow; r <= endRow; r++)
            {
                var pointIndex = (int)(r - dataStartRow);
                if (!cellLookup.TryGetValue((r, dataStartCol), out var cell) || !TryGetChartNumericValue(cell, out var v) || v <= 0)
                    continue;
                ofPiePoints.Add(new OfPiePoint(pointIndex, v, categories.Count > pointIndex ? categories[pointIndex] : ""));
            }

            var ofPiePointCount = endRow >= dataStartRow ? (int)(endRow - dataStartRow + 1) : 0;
            return BuildOfPieModel(model, chart, theme, ofPiePoints, ofPiePointCount, ofPieSeriesName);
        }

        if (chart.Type is ChartType.Pie or ChartType.ThreeDPie or ChartType.Doughnut)
        {
            var pieSeriesName = chart.FirstRowIsHeader && cellLookup.TryGetValue((startRow, dataStartCol), out var pieHeader)
                ? pieHeader.DisplayText
                : "Series 1";
            var pieSeries = new PieSeries
            {
                StrokeThickness = 1.0,
                InnerDiameter = chart.Type == ChartType.Doughnut ? chart.DoughnutHoleSize : 0,
                // DrawingML measures the first slice clockwise from 12 o'clock, while OxyPlot's
                // PieSeries starts at 3 o'clock. Keep authored rotations intact after the fixed
                // coordinate-system adaptation (0° -> -90°, 90° -> 0°).
                StartAngle = chart.FirstSliceAngle - 90.0,
                ExplodedDistance = chart.ExplodedSliceDistance,
                InsideLabelPosition = ChartRenderPolicyPlanner.ResolvePieLabelRadiusFraction(
                    chart.DataLabelPosition,
                    outsideEnd: 0.8),
                AreInsideLabelsAngled = ShouldUseNativePieLabels(chart) && Math.Abs(chart.DataLabelAngle) > 0.5,
                InsideLabelFormat = ShouldUseNativePieLabels(chart) && chart.DataLabelPosition != ChartDataLabelPosition.OutsideEnd
                    ? ChartDataLabelFormatter.GetPieLabelFormat(chart, pieSeriesName)
                    : "",
                OutsideLabelFormat = ShouldUseNativePieLabels(chart) && chart.DataLabelPosition == ChartDataLabelPosition.OutsideEnd
                    ? ChartDataLabelFormatter.GetPieLabelFormat(chart, pieSeriesName)
                    : ""
            };
            var pieFormat = GetSeriesFormat(chart, 0);
            ApplyPieFormat(pieSeries, pieFormat, theme);
            ApplyPieDataLabelStyle(pieSeries, chart, theme);
            var piePalette = BuildExcelSeriesPalette(theme);
            var pieLabelPoints = new List<PieDataLabelPoint>(dataPointCapacity);
            for (uint r = dataStartRow; r <= endRow; r++)
            {
                if (!cellLookup.TryGetValue((r, dataStartCol), out var cell)) continue;
                if (!TryGetChartNumericValue(cell, out var v)) continue;
                var label = categories.Count > (int)(r - dataStartRow) ? categories[(int)(r - dataStartRow)] : "";
                var sliceIndex = pieSeries.Slices.Count;
                var slice = new PieSlice(label, v)
                {
                    IsExploded = IsPieSliceExploded(chart, sliceIndex)
                };
                // Per-point fill (from <c:dPt> in chart XML) takes highest priority;
                // fall back to series-level fill, then palette.
                var pointFill = GetPointFillColor(chart, 0, sliceIndex, theme);
                if (pointFill is { } perPointFill)
                    slice.Fill = ApplyFillAlpha(
                        OxyColor.FromRgb(perPointFill.R, perPointFill.G, perPointFill.B),
                        ChartStylePlanner.FindPointFillFormat(chart, 0, sliceIndex)?.FillAlpha);
                else if (pieFormat?.ResolveFillColor(theme) is { } fill)
                    slice.Fill = ApplyFillAlpha(OxyColor.FromRgb(fill.R, fill.G, fill.B), pieFormat?.FillAlpha);
                else
                    slice.Fill = piePalette[sliceIndex % piePalette.Count];
                pieSeries.Slices.Add(slice);
                pieLabelPoints.Add(new PieDataLabelPoint(label, v));
            }
            model.Series.Add(pieSeries);
            AddPieDataLabelAnnotations(model, chart, theme, pieSeriesName, pieLabelPoints);
            // OxyPlot 2.x PieSeries does not surface per-slice legend entries, so draw a custom
            // legend (color swatch + category label per slice) to match Excel's pie legend.
            AddPieLegendAnnotations(model, chart, theme, pieSeries);
            return model;
        }

        if (chart.Type is ChartType.StackedColumn or ChartType.PercentStackedColumn)
        {
            // Progress-bar idiom: N single-cell series in one column with no categories — synthesize
            // one segment per row in a single category instead of rendering blank.
            if (IsSingleColumnStackedSeriesShape(chart, categories, dataStartRow, endRow, dataStartCol, endCol))
            {
                var synthesized = BuildSingleColumnStackedModel(chart, model, cellLookup, dataStartRow, endRow, dataStartCol, startRow, isBar: false, chart.Type == ChartType.PercentStackedColumn, theme);
                ApplyAxisBounds(synthesized, chart, theme);
                return synthesized;
            }

            var stackedColumnModel = BuildStackedColumnModel(chart, model, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, startRow, chart.Type == ChartType.PercentStackedColumn, theme, pointDataLabelFormats);
            AddStackedSeriesLines(stackedColumnModel, chart, theme, isBar: false);
            ApplyAxisBounds(stackedColumnModel, chart, theme);
            AddChartDataTableAnnotations(stackedColumnModel, chart, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, startRow, theme);
            return stackedColumnModel;
        }

        if (chart.Type is ChartType.StackedBar or ChartType.PercentStackedBar)
        {
            if (IsSingleColumnStackedSeriesShape(chart, categories, dataStartRow, endRow, dataStartCol, endCol))
            {
                var synthesized = BuildSingleColumnStackedModel(chart, model, cellLookup, dataStartRow, endRow, dataStartCol, startRow, isBar: true, chart.Type == ChartType.PercentStackedBar, theme);
                ApplyAxisBounds(synthesized, chart, theme);
                return synthesized;
            }

            var stackedBarModel = BuildStackedBarModel(chart, model, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, startRow, chart.Type == ChartType.PercentStackedBar, theme, pointDataLabelFormats);
            AddStackedSeriesLines(stackedBarModel, chart, theme, isBar: true);
            ApplyAxisBounds(stackedBarModel, chart, theme);
            AddChartDataTableAnnotations(stackedBarModel, chart, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, startRow, theme);
            return stackedBarModel;
        }

        if (chart.Type is ChartType.StackedArea or ChartType.PercentStackedArea)
        {
            var stackedAreaModel = BuildStackedAreaModel(chart, model, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, startRow, chart.Type == ChartType.PercentStackedArea, theme, pointDataLabelFormats);
            ApplyAxisBounds(stackedAreaModel, chart, theme);
            AddChartDataTableAnnotations(stackedAreaModel, chart, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, startRow, theme);
            return stackedAreaModel;
        }

        if (chart.Type == ChartType.Bubble)
        {
            var bubbleModel = BuildBubbleModel(chart, model, cellLookup, categories, dataStartRow, endRow, startCol, endCol, startRow, theme, pointDataLabelFormats, out var trendPoints);
            foreach (var (bubbleSeriesIndex, bubbleTrendPoints) in trendPoints)
                AddTrendlineIfRequested(bubbleModel, chart, theme, bubbleTrendPoints, trendlineSeriesIndex: bubbleSeriesIndex);
            ApplyAxisBounds(bubbleModel, chart, theme);
            AddChartDataTableAnnotations(bubbleModel, chart, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, startRow, theme);
            return bubbleModel;
        }

        if (chart.Type == ChartType.Radar)
        {
            var radarModel = BuildRadarModel(chart, model, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, startRow, theme);
            AddChartDataTableAnnotations(radarModel, chart, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, startRow, theme);
            return radarModel;
        }

        if (chart.Type == ChartType.Stock)
        {
            var stockModel = BuildStockModel(chart, model, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, startRow, theme);
            // Excel's automatic value-axis scale (zero baseline only for a wide spread, 5% headroom).
            ApplyAxisBounds(stockModel, chart, theme);
            AddChartDataTableAnnotations(stockModel, chart, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, startRow, theme);
            return stockModel;
        }

        if (chart.Type is ChartType.Surface or ChartType.ThreeDSurface)
        {
            var surfaceModel = BuildSurfaceModel(chart, model, ChartViewportCellAccessorBuilder.BuildValueAccessor(resolvedCells), theme);
            AddChartDataTableAnnotations(surfaceModel, chart, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, startRow, theme);
            return surfaceModel;
        }

        if (chart.Type == ChartType.Waterfall)
        {
            var waterfallModel = BuildWaterfallModel(chart, model, cellLookup, categories, dataStartRow, endRow, dataStartCol, theme);
            ApplyAxisBounds(waterfallModel, chart, theme);
            SuppressChartExPlotBorder(waterfallModel, chart);
            return waterfallModel;
        }

        if (chart.Type == ChartType.Histogram)
        {
            var histogramModel = BuildHistogramModel(chart, model, cellLookup, dataStartRow, endRow, dataStartCol, theme);
            ApplyAxisBounds(histogramModel, chart, theme);
            SuppressChartExPlotBorder(histogramModel, chart);
            return histogramModel;
        }

        if (chart.Type == ChartType.Pareto)
            return BuildParetoModel(chart, model, cellLookup, categories, dataStartRow, endRow, dataStartCol, theme);

        if (chart.Type == ChartType.BoxAndWhisker)
            return BuildBoxAndWhiskerModel(chart, model, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, startRow, theme);

        if (chart.Type == ChartType.Treemap)
            return BuildTreemapModel(chart, model, cellLookup, categories, dataStartRow, endRow, dataStartCol, theme);

        if (chart.Type == ChartType.Sunburst)
            return BuildSunburstModel(chart, model, cellLookup, categories, dataStartRow, endRow, dataStartCol, theme);

        if (chart.Type == ChartType.Funnel)
            return BuildFunnelModel(chart, model, cellLookup, categories, dataStartRow, endRow, dataStartCol, theme);

        // Column / Line: one series per data column
        // Excel stores trendlines per series: source points are collected for every series that carries one.
        var trendlineSources = new List<(int SeriesIndex, List<DataPoint> Points)>();
        // Tag every plotted OxyPlot series with its chart series index so per-series overlays (error
        // bars) can look up the right series' settings; flushed lazily because the branches below add
        // their series in several places.
        var taggedSeriesCount = model.Series.Count;
        var pendingTagSeriesIndex = -1;
        void FlushSeriesTags()
        {
            for (; taggedSeriesCount < model.Series.Count; taggedSeriesCount++)
                model.Series[taggedSeriesCount].Tag ??= pendingTagSeriesIndex;
        }
        // For clustered (grouped) Column charts each non-overlay series gets a disjoint sub-slot
        // within the category so the bars sit side by side rather than overdrawing each other.
        var clusteredColumnCount = chart.Type is ChartType.Column or ChartType.ThreeDColumn
            ? CountClusteredBarSeries(chart, dataStartCol, endCol)
            : 0;
        // Same count, computed for a plain (non-stacked) Bar/ThreeDBar chart so "Vary colors by
        // point" below can tell whether this is the chart's sole plotted series (Excel's only
        // varyColors shape for bar/column charts — see ChartStylePlanner.ResolveVaryColorsPointFill).
        var barChartSeriesCount = chart.Type is ChartType.Bar or ChartType.ThreeDBar
            ? CountClusteredBarSeries(chart, dataStartCol, endCol)
            : 0;
        var clusteredColumnOrdinal = 0;
        // Per-clustered-bar-series value lists (category index -> value), captured so a
        // Budget-vs-Actual <c:upDownBars> deviation overlay can be drawn between the first two
        // bar series after the main loop. Only collected for clustered column charts.
        var clusteredBarValues = new List<List<double?>>();
        // Lazily built only when a single-series Column/Bar chart actually needs to resolve
        // "Vary colors by point" (ChartStylePlanner.ResolveVaryColorsPointFill below).
        CellColor[]? varyColorsPalette = null;
        // R131-render-chart-date-category-axis: computed ONCE (not per-column/per-series) since
        // every Column/Area/Line series sharing this category axis needs the SAME per-category X
        // position. When this succeeds, Column/Area/Line below plot at the parsed date's actual
        // proportional position instead of the plain 0,1,2… index; when it fails (chart isn't a
        // date axis, or any category isn't parseable as a date) dateCategoryPositions stays null and
        // every call site below falls back to its original index-based behavior unchanged.
        var hasDateCategoryAxis = TryBuildDateCategoryAxis(chart, categories, out var dateCategoryAxisTemplate, out var dateCategoryPositionsArray);
        double[]? dateCategoryPositions = hasDateCategoryAxis ? dateCategoryPositionsArray : null;
        // Stacked Line / 100% Stacked Line (ChartType.Line + LineGrouping): running per-point stack
        // bases shared by every series, plus the per-point totals a 100% stack normalizes against.
        var isStackedLine = ChartTypeSupport.IsStackedLine(chart);
        var isPercentStackedLine = ChartTypeSupport.IsPercentStackedLine(chart);
        var stackedLinePointCount = isStackedLine ? GetDataPointCapacity(dataStartRow, endRow) : 0;
        var stackedLineBases = new double[stackedLinePointCount];
        var (stackedLinePositiveTotals, stackedLineNegativeTotals) = isPercentStackedLine
            ? CalculateStackedPercentTotals(cellLookup, stackedLinePointCount, dataStartRow, endRow, dataStartCol, endCol)
            : ([], []);
        var (stackedLineAxisMinimum, stackedLineAxisMaximum) =
            GetStackedPercentAxisBounds(isPercentStackedLine, stackedLinePositiveTotals, stackedLineNegativeTotals);
        for (uint col = dataStartCol; col <= endCol; col++)
        {
            if (ShouldSkipScatterXColumn(chart, col, dataStartCol))
                continue;

            if (!ShouldRenderColumnAsSeries(chart, col, dataStartCol, endCol))
                continue;

            var seriesIndex = GetSeriesIndex(chart, col, dataStartCol, endCol);
            FlushSeriesTags();
            pendingTagSeriesIndex = seriesIndex;
            string seriesName = chart.FirstRowIsHeader && cellLookup.TryGetValue((startRow, col), out var hdr)
                ? hdr.DisplayText : $"Series {seriesIndex + 1}";

            if (chart.Type is ChartType.Column or ChartType.ThreeDColumn)
            {
                if (!model.Axes.Any())
                {
                    if (hasDateCategoryAxis && dateCategoryAxisTemplate is not null)
                    {
                        model.Axes.Add(dateCategoryAxisTemplate);
                    }
                    else
                    {
                        // When there are no category labels (no <c:cat> in the series) the effective
                        // data-point count comes from the row range so the x-axis spans all points.
                        var categoryOrRowCount = categories.Count > 0
                            ? categories.Count
                            : (int)(endRow - dataStartRow + 1);
                        model.Axes.Add(CreateCenteredIndexedCategoryAxis(AxisPosition.Bottom, chart.XAxisTitle, categories, categoryOrRowCount));
                    }
                    model.Axes.Add(new LinearAxis { Position = AxisPosition.Left, Title = chart.YAxisTitle });
                    AddSecondaryAxisIfRequested(model, chart);
                }

                if (IsComboScatterSeries(chart, seriesIndex))
                {
                    var scatterSeries = new ScatterSeries
                    {
                        Title = seriesName,
                        MarkerType = MarkerType.Circle,
                        MarkerSize = 4,
                        YAxisKey = UsesSecondaryAxis(chart, seriesIndex) ? SecondaryYAxisKey : null
                    };
                    ApplyScatterFormat(scatterSeries, GetSeriesFormat(chart, seriesIndex), theme);
                    var scatterPointIndex = 0;
                    for (uint r = dataStartRow; r <= endRow; r++, scatterPointIndex++)
                    {
                        if (cellLookup.TryGetValue((r, col), out var cell)
                            && TryGetChartNumericValue(cell, out var v))
                        {
                            var scatterX = dateCategoryPositions is not null && scatterPointIndex < dateCategoryPositions.Length
                                ? dateCategoryPositions[scatterPointIndex]
                                : scatterPointIndex;
                            scatterSeries.Points.Add(new ScatterPoint(scatterX, v));
                        }
                    }
                    model.Series.Add(scatterSeries);
                    continue;
                }

                if (IsComboAreaSeries(chart, seriesIndex))
                {
                    var comboArea = new AreaSeries
                    {
                        Title = IsLegendEntryDeleted(chart, seriesIndex) ? "" : seriesName,
                        YAxisKey = UsesSecondaryAxis(chart, seriesIndex) ? SecondaryYAxisKey : null
                    };
                    ApplyAreaFormat(comboArea, GetSeriesFormat(chart, seriesIndex), theme);
                    var comboAreaIndex = 0;
                    for (uint r = dataStartRow; r <= endRow; r++, comboAreaIndex++)
                    {
                        var areaX = dateCategoryPositions is not null && comboAreaIndex < dateCategoryPositions.Length ? dateCategoryPositions[comboAreaIndex] : comboAreaIndex;
                        if (cellLookup.TryGetValue((r, col), out var areaCell) && TryGetChartNumericValue(areaCell, out var areaValue))
                            comboArea.Points.Add(new DataPoint(areaX, areaValue));
                        else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero)
                            comboArea.Points.Add(new DataPoint(areaX, 0));
                    }
                    model.Series.Add(comboArea);
                    continue;
                }

                if (IsComboLineSeries(chart, seriesIndex))
                {
                    var lineSeries = CreateLineSeries(chart, seriesName, seriesIndex, theme);
                    AddLinePoints(lineSeries, chart, cellLookup, dataStartRow, endRow, col, chart.HasTrendline(seriesIndex) ? new List<DataPoint>() : null, out var comboTrendPoints, dateCategoryPositions);
                    if (comboTrendPoints is not null)
                        trendlineSources.Add((seriesIndex, comboTrendPoints));
                    AddLineDataLabelAnnotations(model, chart, theme, pointDataLabelFormats, lineSeries, seriesName, seriesIndex, categories);
                    model.Series.Add(lineSeries);
                    continue;
                }

                var series = new ShapedRectangleBarSeries
                {
                    Shape = ResolveThreeDBarShape(chart, seriesIndex),
                    // When the chart XML marks this series' legend entry as deleted
                    // (e.g. bullet-chart helper series "Max Invisible", "Max Outline"),
                    // suppress the legend entry by leaving the title blank.
                    Title = IsLegendEntryDeleted(chart, seriesIndex) ? "" : seriesName,
                    LabelFormatString = ChartDataLabelFormatter.GetNativeValueLabelFormat(chart, 4),
                    YAxisKey = UsesSecondaryAxis(chart, seriesIndex) ? SecondaryYAxisKey : null
                };
                var seriesFormat = GetSeriesFormat(chart, seriesIndex);
                ApplyRectangleBarFormat(series, seriesFormat, theme);
                ApplyNativeDataLabelStyle(series, chart, theme);
                var trendPoints = chart.HasTrendline(seriesIndex) ? new List<DataPoint>() : null;
                var colHalfWidth = ColumnBarHalfWidth(chart);
                var (clusterLeft, clusterRight) = ClusteredBarOffsets(colHalfWidth, clusteredColumnOrdinal, clusteredColumnCount, EffectiveBarOverlap(chart));
                clusteredColumnOrdinal++;
                var barCategoryValues = new List<double?>();
                var i = 0;
                for (uint r = dataStartRow; r <= endRow; r++, i++)
                {
                    // R131-render-chart-date-category-axis: x is the date-proportional position
                    // (matching the DateTimeAxis added above) when this is a date category axis,
                    // otherwise the plain category index exactly as before.
                    var x = dateCategoryPositions is not null && i < dateCategoryPositions.Length ? dateCategoryPositions[i] : i;
                    if (cellLookup.TryGetValue((r, col), out var cell)
                        && TryGetChartNumericValue(cell, out var v))
                    {
                        var columnBarItem = new RectangleBarItem(x + clusterLeft, Math.Min(0, v), x + clusterRight, Math.Max(0, v));
                        // "Vary colors by point" (c:varyColors) only applies when this is the
                        // chart's sole plotted series — matching Excel, which otherwise needs one
                        // color per series for the legend to make sense.
                        if (chart.VaryColorsByPoint == true &&
                            ChartStylePlanner.ResolveVaryColorsPointFill(chart, seriesIndex, i, clusteredColumnCount, theme, varyColorsPalette ??= ChartStylePlanner.BuildExcelSeriesPalette(theme)) is { } varyColor)
                        {
                            columnBarItem.Color = OxyColor.FromRgb(varyColor.R, varyColor.G, varyColor.B);
                        }
                        // R91-render-chart-series-format-5-2: "Invert if negative" takes precedence
                        // over vary-by-point for this bar -- it is Excel's stronger, value-specific
                        // visual cue for a negative point, distinct from the per-point palette color.
                        if (ResolveInvertIfNegativeItemColor(seriesFormat, v) is { } invertColor)
                        {
                            columnBarItem.Color = invertColor;
                        }
                        series.Items.Add(columnBarItem);
                        trendPoints?.Add(new DataPoint(x, v));
                        barCategoryValues.Add(v);
                        // OxyPlot's RectangleBarSeries never draws its own LabelFormatString, so plain value
                        // labels on clustered columns use the same annotation path as the other label styles.
                        if (ShouldUseAnnotationLabels(chart) || ShouldUseNativeValueLabels(chart))
                            AddDataLabelAnnotation(model, chart, theme, pointDataLabelFormats, seriesName, seriesIndex, i, ChartDataLabelTextPlanner.GetCategory(categories, i), x + ((clusterLeft + clusterRight) / 2.0), v, v);
                    }
                    else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero
                        && cellLookup.TryGetValue((r, col), out cell)
                        && IsChartBlank(cell))
                    {
                        series.Items.Add(new RectangleBarItem(x + clusterLeft, 0, x + clusterRight, 0));
                        trendPoints?.Add(new DataPoint(x, 0));
                        barCategoryValues.Add(0);
                        if (ShouldUseAnnotationLabels(chart))
                            AddDataLabelAnnotation(model, chart, theme, pointDataLabelFormats, seriesName, seriesIndex, i, ChartDataLabelTextPlanner.GetCategory(categories, i), x, 0, 0);
                    }
                    else
                    {
                        barCategoryValues.Add(null);
                    }
                }
                if (trendPoints is not null)
                    trendlineSources.Add((seriesIndex, trendPoints));
                clusteredBarValues.Add(barCategoryValues);
                model.Series.Add(series);
            }
            else if (chart.Type is ChartType.Bar or ChartType.ThreeDBar)
            {
                if (!model.Axes.Any(a => a is CategoryAxis))
                {
                    model.Axes.Add(CreateCategoryAxis(AxisPosition.Left, chart.YAxisTitle, categories));
                    model.Axes.Add(new LinearAxis { Position = AxisPosition.Bottom, Title = chart.XAxisTitle });
                }

                var series = new ShapedBarSeries
                {
                    Shape = ResolveThreeDBarShape(chart, seriesIndex),
                    Title = IsLegendEntryDeleted(chart, seriesIndex) ? "" : seriesName,
                    LabelFormatString = ChartDataLabelFormatter.GetNativeValueLabelFormat(chart, 0),
                    LabelPlacement = ToOxyLabelPlacement(chart.DataLabelPosition)
                };
                ApplyBarFormat(series, GetSeriesFormat(chart, seriesIndex), theme);
                ApplyNativeDataLabelStyle(series, chart, theme);
                var trendPoints = chart.HasTrendline(seriesIndex) ? new List<DataPoint>() : null;
                var i = 0;
                for (uint r = dataStartRow; r <= endRow; r++, i++)
                {
                    if (cellLookup.TryGetValue((r, col), out var cell)
                        && TryGetChartNumericValue(cell, out var v))
                    {
                        var barItem = new BarItem { Value = v };
                        if (chart.VaryColorsByPoint == true &&
                            ChartStylePlanner.ResolveVaryColorsPointFill(chart, seriesIndex, i, barChartSeriesCount, theme, varyColorsPalette ??= ChartStylePlanner.BuildExcelSeriesPalette(theme)) is { } varyColor)
                        {
                            barItem.Color = OxyColor.FromRgb(varyColor.R, varyColor.G, varyColor.B);
                        }
                        series.Items.Add(barItem);
                        trendPoints?.Add(new DataPoint(i, v));
                        if (ShouldUseAnnotationLabels(chart))
                            AddDataLabelAnnotation(model, chart, theme, pointDataLabelFormats, seriesName, seriesIndex, i, ChartDataLabelTextPlanner.GetCategory(categories, i), v, i, v);
                    }
                    else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero
                        && cellLookup.TryGetValue((r, col), out cell)
                        && IsChartBlank(cell))
                    {
                        series.Items.Add(new BarItem { Value = 0 });
                        trendPoints?.Add(new DataPoint(i, 0));
                        if (ShouldUseAnnotationLabels(chart))
                            AddDataLabelAnnotation(model, chart, theme, pointDataLabelFormats, seriesName, seriesIndex, i, ChartDataLabelTextPlanner.GetCategory(categories, i), 0, i, 0);
                    }
                }
                if (trendPoints is not null)
                    trendlineSources.Add((seriesIndex, trendPoints));
                model.Series.Add(series);
            }
            else if (chart.Type is ChartType.Area or ChartType.ThreeDArea)
            {
                if (!model.Axes.Any())
                {
                    if (hasDateCategoryAxis && dateCategoryAxisTemplate is not null)
                    {
                        model.Axes.Add(dateCategoryAxisTemplate);
                    }
                    else
                    {
                        model.Axes.Add(CreateLineAreaCategoryAxis(chart, categories));
                    }
                    model.Axes.Add(new LinearAxis { Position = AxisPosition.Left, Title = chart.YAxisTitle });
                    AddSecondaryAxisIfRequested(model, chart);
                }

                if (IsComboLineSeries(chart, seriesIndex))
                {
                    var lineSeries = CreateLineSeries(chart, seriesName, seriesIndex, theme);
                    AddLinePoints(lineSeries, chart, cellLookup, dataStartRow, endRow, col, chart.HasTrendline(seriesIndex) ? new List<DataPoint>() : null, out var comboTrendPoints, dateCategoryPositions);
                    if (comboTrendPoints is not null)
                        trendlineSources.Add((seriesIndex, comboTrendPoints));
                    AddLineDataLabelAnnotations(model, chart, theme, pointDataLabelFormats, lineSeries, seriesName, seriesIndex, categories);
                    model.Series.Add(lineSeries);
                    continue;
                }

                var series = new AreaSeries
                {
                    Title = seriesName,
                    LabelFormatString = ChartDataLabelFormatter.GetNativeValueLabelFormat(chart, 1)
                };
                ApplyAreaFormat(series, GetSeriesFormat(chart, seriesIndex), theme);
                ApplyNativeDataLabelStyle(series, chart, theme);
                var trendPoints = chart.HasTrendline(seriesIndex) ? new List<DataPoint>() : null;
                int i = 0;
                for (uint r = dataStartRow; r <= endRow; r++, i++)
                {
                    var x = dateCategoryPositions is not null && i < dateCategoryPositions.Length ? dateCategoryPositions[i] : i;
                    if (cellLookup.TryGetValue((r, col), out var cell)
                        && TryGetChartNumericValue(cell, out var v))
                    {
                        series.Points.Add(new DataPoint(x, v));
                        trendPoints?.Add(new DataPoint(x, v));
                        if (ShouldUseAnnotationLabels(chart))
                            AddDataLabelAnnotation(model, chart, theme, pointDataLabelFormats, seriesName, seriesIndex, i, ChartDataLabelTextPlanner.GetCategory(categories, i), x, v, v);
                    }
                    else if (cellLookup.TryGetValue((r, col), out cell) && IsChartBlank(cell))
                    {
                        if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero)
                        {
                            series.Points.Add(new DataPoint(x, 0));
                            trendPoints?.Add(new DataPoint(x, 0));
                            if (ShouldUseAnnotationLabels(chart))
                                AddDataLabelAnnotation(model, chart, theme, pointDataLabelFormats, seriesName, seriesIndex, i, ChartDataLabelTextPlanner.GetCategory(categories, i), x, 0, 0);
                        }
                        else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Gap)
                        {
                            series.Points.Add(new DataPoint(x, double.NaN));
                        }
                    }
                }
                if (trendPoints is not null)
                    trendlineSources.Add((seriesIndex, trendPoints));
                model.Series.Add(series);
            }
            else if (chart.Type == ChartType.Scatter)
            {
                if (!model.Axes.Any())
                {
                    model.Axes.Add(new LinearAxis { Position = AxisPosition.Bottom, Title = chart.XAxisTitle });
                    model.Axes.Add(new LinearAxis { Position = AxisPosition.Left, Title = chart.YAxisTitle });
                    AddSecondaryAxisIfRequested(model, chart);
                }

                var series = new ConnectedScatterSeries
                {
                    Title = seriesName,
                    MarkerType = MarkerType.Circle,
                    LabelFormatString = ChartDataLabelFormatter.GetNativeValueLabelFormat(chart, 1),
                    LabelMargin = ToLabelMargin(chart.DataLabelPosition),
                    YAxisKey = UsesSecondaryAxis(chart, seriesIndex) ? SecondaryYAxisKey : null
                };
                ApplyScatterFormat(series, GetSeriesFormat(chart, seriesIndex), theme);
                ApplyNativeDataLabelStyle(series, chart, theme);
                var xCol = chart.FirstColIsCategories ? startCol : dataStartCol;
                var trendPoints = chart.HasTrendline(seriesIndex) ? new List<DataPoint>() : null;
                for (uint r = dataStartRow; r <= endRow; r++)
                {
                    if (!cellLookup.TryGetValue((r, xCol), out var xCell) ||
                        !TryGetChartNumericValue(xCell, out var x))
                        x = r - dataStartRow;

                    if (cellLookup.TryGetValue((r, col), out var yCell)
                        && TryGetChartNumericValue(yCell, out var y))
                    {
                        series.Points.Add(new ScatterPoint(x, y));
                        trendPoints?.Add(new DataPoint(x, y));
                        if (ShouldUseAnnotationLabels(chart))
                            AddDataLabelAnnotation(model, chart, theme, pointDataLabelFormats, seriesName, seriesIndex, (int)(r - dataStartRow), ChartDataLabelTextPlanner.GetCategory(categories, (int)(r - dataStartRow)), x, y, y);
                    }
                }
                if (trendPoints is not null)
                    trendlineSources.Add((seriesIndex, trendPoints));
                AddScatterConnectingLine(model, chart, seriesIndex, series, theme);
                model.Series.Add(series);
            }
            else // Line / 3D Line
            {
                if (!model.Axes.Any())
                {
                    if (hasDateCategoryAxis && dateCategoryAxisTemplate is not null)
                    {
                        model.Axes.Add(dateCategoryAxisTemplate);
                    }
                    else
                    {
                        model.Axes.Add(CreateLineAreaCategoryAxis(chart, categories));
                    }
                    model.Axes.Add(new LinearAxis
                    {
                        Position = AxisPosition.Left,
                        Title = chart.YAxisTitle,
                        Minimum = stackedLineAxisMinimum,
                        Maximum = stackedLineAxisMaximum
                    });
                    if (!isStackedLine)
                        AddSecondaryAxisIfRequested(model, chart);
                }

                var series = CreateLineSeries(chart, seriesName, seriesIndex, theme);
                if (isStackedLine)
                {
                    // Stacked lines don't split across a secondary axis (like every stacked type) and
                    // carry no trendline: Excel offers neither for stacked line subtypes.
                    series.YAxisKey = null;
                    AddStackedLinePoints(
                        model, series, chart, theme, pointDataLabelFormats, seriesName, seriesIndex, categories,
                        cellLookup, dataStartRow, endRow, col, dateCategoryPositions,
                        stackedLineBases,
                        isPercentStackedLine, stackedLinePositiveTotals, stackedLineNegativeTotals);
                    model.Series.Add(series);
                    continue;
                }

                var trendPoints = chart.HasTrendline(seriesIndex) ? new List<DataPoint>() : null;
                AddLinePoints(series, chart, cellLookup, dataStartRow, endRow, col, trendPoints, out trendPoints, dateCategoryPositions);
                if (trendPoints is not null)
                    trendlineSources.Add((seriesIndex, trendPoints));
                AddLineDataLabelAnnotations(model, chart, theme, pointDataLabelFormats, series, seriesName, seriesIndex, categories);
                model.Series.Add(series);
            }
        }

        FlushSeriesTags();

        // Excel z-order for a column + area combo: filled areas sit behind the columns and lines.
        if (chart.ComboAreaSeriesIndexes.Count > 0)
        {
            var comboAreas = model.Series
                .Where(s => s is AreaSeries && s.Tag is int tagged && ChartRenderPolicyPlanner.IsComboAreaSeries(chart, tagged))
                .ToList();
            foreach (var comboArea in comboAreas)
                model.Series.Remove(comboArea);
            for (var k = 0; k < comboAreas.Count; k++)
                model.Series.Insert(k, comboAreas[k]);
        }

        // OxyPlot has no native three-dimensional bar primitives.  Keep the ordinary series as
        // the front faces (so axes, hit testing and data labels retain their established behavior)
        // and add the small projected top/right faces Excel shows for the native bar3DChart family.
        // The projection is deliberately limited to the two rectangular 3-D families; it does not
        // pretend to provide a generic 3-D camera for other chart kinds.
        AddThreeDBarAndColumnFaces(model, chart, theme);
        AddDeviationOverlay(model, chart, theme, clusteredBarValues);
        AddRangeDataLabelAnnotations(model, chart, theme, clusteredBarValues, categories);
        foreach (var (trendSeriesIndex, trendSourcePoints) in trendlineSources)
            AddTrendlineIfRequested(
                model,
                chart,
                theme,
                trendSourcePoints,
                swapTrendlineAxes: chart.Type == ChartType.Bar,
                trendlineSeriesIndex: trendSeriesIndex,
                // Excel fits a trendline over a plain category axis in 1-based category numbers.
                categoryOrigin: chart.Type == ChartType.Scatter || hasDateCategoryAxis ? 0 : 1);
        ApplyAxisBounds(model, chart, theme);
        AddChartDataTableAnnotations(model, chart, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, startRow, theme);

        return model;
    }

    /// <summary>Excel draws no outline around a chartEx (waterfall / histogram) plot area unless one is authored.</summary>
    private static void SuppressChartExPlotBorder(PlotModel model, ChartModel chart)
    {
        if (chart.PlotAreaNoLine is null && chart.PlotAreaBorderColor is null && chart.PlotAreaBorderThemeColor is null)
            model.PlotAreaBorderThickness = new OxyThickness(0);
    }

    /// <summary>
    /// Resolves the effective Series Overlap percentage for a clustered column/bar chart,
    /// mirroring Excel's own native default: when the chart XML has no explicit
    /// <c>&lt;c:overlap&gt;</c> (<see cref="ChartModel.BarOverlap"/> is null), real Excel still
    /// draws clustered 2-D bar/column charts with overlap=-27 (a small gap between bars in the
    /// same cluster) -- see <c>XlsxChartPartReader.Bar.cs</c>'s NormalizeExcelNativeDefaultBarOverlap,
    /// which maps a written -27 back to null on read so a default chart round-trips cleanly.
    /// Falling back to a literal 0 here (edge-to-edge bars) would silently diverge from Excel's
    /// rendering for the overwhelming majority of real-world clustered charts, and from the
    /// equivalent default applied by the shared Avalonia ChartLayoutEngine, so the null case must
    /// resolve to -27 for the same chart-type family the writer/reader normalize, and to 0 for
    /// 3-D bar/column (which Excel does not apply the -27 default to).
    /// </summary>
    private static int EffectiveBarOverlap(ChartModel chart) =>
        ChartRenderPolicyPlanner.ResolveEffectiveBarOverlap(chart);

    /// <summary>
    /// Builds a compatibility cell lookup (plus matching row/column bounds) from the shared
    /// <see cref="ChartDataPlan"/> so every
    /// chart-type branch in <see cref="BuildPlotModel"/> can render a fallback-loaded chart through
    /// EXACTLY the same code that renders a live cell-range-backed one -- see the call site's
    /// comment for why this single substitution point replaces the old per-type-only
    /// BuildPlotModelFromEmbeddedData special case (which implemented just Column/Bar).
    /// <para>
    /// Row 1 holds series names and rows 2.. hold numeric values. Scatter and Bubble reserve column
    /// 1 for shared X values; Bubble materializes each size list in the column after its Y values.
    /// Stock materializes the shared planner's merged Open/High/Low/Close shape. OxyPlot-specific
    /// series creation continues to consume this matrix without owning the portable extraction.
    /// </para>
    /// </summary>
    private static (
        Dictionary<(uint Row, uint Col), DisplayCell> Lookup,
        uint StartRow,
        uint DataStartRow,
        uint EndRow,
        uint StartCol,
        uint DataStartCol,
        uint EndCol) BuildEmbeddedCellLookup(ChartModel chart, ChartDataPlan dataPlan)
    {
        const uint headerRow = 1;
        const uint dataStartRow = 2;

        var maxPoints = dataPlan.Categories.Count;
        foreach (var series in dataPlan.Series)
        {
            maxPoints = Math.Max(maxPoints, series.Values.Count);
            maxPoints = Math.Max(maxPoints, series.XValues?.Count ?? 0);
            maxPoints = Math.Max(maxPoints, series.SizeValues?.Count ?? 0);
        }
        var endRow = maxPoints > 0 ? dataStartRow + (uint)maxPoints - 1 : dataStartRow;

        var isXyChart = chart.Type is ChartType.Scatter or ChartType.Bubble;
        var isBubble = chart.Type == ChartType.Bubble;
        var lookup = new Dictionary<(uint Row, uint Col), DisplayCell>();

        if (chart.Type == ChartType.Stock && dataPlan.Series.FirstOrDefault() is { } stock)
        {
            var column = 1u;
            if (chart.StockSubtype is StockChartSubtype.VolumeHighLowClose or StockChartSubtype.VolumeOpenHighLowClose)
                column++;
            if (stock.OpenValues is { } openValues)
                AddEmbeddedValues(lookup, dataStartRow, column++, openValues);
            if (stock.HighValues is { } highValues)
                AddEmbeddedValues(lookup, dataStartRow, column++, highValues);
            if (stock.LowValues is { } lowValues)
                AddEmbeddedValues(lookup, dataStartRow, column++, lowValues);
            AddEmbeddedValues(lookup, dataStartRow, column, stock.Values);
            return (lookup, headerRow, dataStartRow, endRow, 1, 1, column);
        }

        if (isXyChart && dataPlan.Series.Count > 0)
        {
            // Shared X column at col 1, populated from the FIRST series' cached X values (every
            // Scatter/Bubble series in a chart normally shares one X range; a chart whose series
            // genuinely disagree on X is the one case this fallback does not reproduce exactly).
            var xSource = dataPlan.Series[0].XValues ?? [];
            for (var p = 0; p < xSource.Count; p++)
            {
                var x = xSource[p];
                var row = dataStartRow + (uint)p;
                lookup[(row, 1u)] = new DisplayCell(row, 1u, new NumberValue(x), x.ToString(CultureInfo.InvariantCulture), null, StyleId.Default, null);
            }
        }

        const uint dataStartCol = 1; // Scatter/Bubble: col 1 is the shared X column (skipped as a series); others: col 1 is series 0.
        var seriesColStride = isBubble ? 2u : 1u;
        var firstSeriesCol = isXyChart ? 2u : 1u;

        for (var i = 0; i < dataPlan.Series.Count; i++)
        {
            var col = firstSeriesCol + (uint)i * seriesColStride;
            var series = dataPlan.Series[i];
            if (!string.IsNullOrEmpty(series.Name))
                lookup[(headerRow, col)] = new DisplayCell(headerRow, col, null, series.Name, null, StyleId.Default, null);

            AddEmbeddedValues(lookup, dataStartRow, col, series.Values);

            // R117-io-chart-embedded-bubble-size-1: populate the trailing size column (col + 1)
            // from the series' own cached <c:bubbleSize> numCache when the reader captured one, so
            // BuildBubbleModel's sizeCol lookup finds the real per-point size instead of always
            // defaulting to 1 (uniform bubbles). Falls through to the pre-existing empty-column
            // behavior when SizeValues is null (every non-Bubble chart type, or a Bubble chart whose
            // source XML genuinely had no bubbleSize cache).
            if (isBubble && series.SizeValues is { } sizeValues)
            {
                var sizeCol = col + 1;
                for (var p = 0; p < sizeValues.Count; p++)
                {
                    if (sizeValues[p] is not { } size)
                        continue;
                    var row = dataStartRow + (uint)p;
                    lookup[(row, sizeCol)] = new DisplayCell(row, sizeCol, new NumberValue(size), size.ToString(CultureInfo.InvariantCulture), null, StyleId.Default, null);
                }
            }
        }

        var lastSeriesCol = dataPlan.Series.Count > 0 ? firstSeriesCol + (uint)(dataPlan.Series.Count - 1) * seriesColStride : firstSeriesCol;
        // Bubble reserves one trailing column for the size series -- populated above from
        // SizeValues when the reader captured a bubbleSize cache, otherwise left empty (uncached).
        var endCol = isBubble ? lastSeriesCol + 1 : lastSeriesCol;

        // StartCol mirrors DataStartCol here (both are the synthesized column 1) so that any
        // caller which -- like BuildBubbleModel -- deliberately reads the *unshifted* start
        // column (ignoring FirstColIsCategories) still lands on the column this method actually
        // populated, instead of the stale live chart.DataRange.Start.Col the substitution never
        // rewrites.
        return (lookup, headerRow, dataStartRow, endRow, dataStartCol, dataStartCol, endCol);
    }

    private static void AddEmbeddedValues(
        IDictionary<(uint Row, uint Col), DisplayCell> lookup,
        uint dataStartRow,
        uint column,
        IReadOnlyList<double?> values)
    {
        for (var pointIndex = 0; pointIndex < values.Count; pointIndex++)
        {
            if (values[pointIndex] is not { } value)
                continue;

            var row = dataStartRow + (uint)pointIndex;
            lookup[(row, column)] = new DisplayCell(
                row,
                column,
                new NumberValue(value),
                value.ToString(CultureInfo.InvariantCulture),
                null,
                StyleId.Default,
                null);
        }
    }

    /// <summary>
    /// Re-keys a chart cell lookup into transposed (virtual) coordinates for Excel's
    /// "Switch Row/Column" (<see cref="ChartModel.SeriesInRows"/>): virtual (row, col) = actual
    /// (startRow + (col - startCol), startCol + (row - startRow)). The start corner is shared, so
    /// only the end extents swap; the series extraction below then reads each ROW of the actual
    /// range as one series (names from the first column, categories from the first row) without
    /// any per-chart-type changes.
    /// </summary>
    private static (Dictionary<(uint Row, uint Col), DisplayCell> Lookup, uint EndRow, uint EndCol) TransposeChartCellLookup(
        Dictionary<(uint Row, uint Col), DisplayCell> lookup,
        uint startRow,
        uint startCol,
        uint endRow,
        uint endCol)
    {
        var transposed = new Dictionary<(uint Row, uint Col), DisplayCell>(lookup.Count);
        foreach (var entry in lookup)
        {
            var target = ChartRenderPolicyPlanner.TransposeCoordinate(
                entry.Key.Row,
                entry.Key.Col,
                startRow,
                startCol);
            transposed[(target.Row, target.Column)] = entry.Value;
        }

        var transposedEnd = ChartRenderPolicyPlanner.ResolveTransposedEnd(startRow, startCol, endRow, endCol);
        return (transposed, transposedEnd.EndRow, transposedEnd.EndColumn);
    }

    private static Dictionary<(uint Row, uint Col), DisplayCell> BuildChartCellLookup(
        IReadOnlyDictionary<(uint Row, uint Column), ChartViewportCell> resolved)
    {
        var lookup = new Dictionary<(uint Row, uint Col), DisplayCell>(resolved.Count);
        foreach (var cell in resolved.Values)
        {
            lookup[(cell.Row, cell.Column)] = new DisplayCell(
                cell.Row,
                cell.Column,
                cell.RawValue,
                cell.DisplayText,
                null,
                StyleId.Default,
                null);
        }

        return lookup;
    }

    private static int GetDataPointCapacity(uint dataStartRow, uint endRow)
    {
        if (endRow < dataStartRow)
            return 0;

        var count = endRow - dataStartRow + 1;
        return count > int.MaxValue ? int.MaxValue : (int)count;
    }

    /// <summary>
    /// Formats a category-axis label. When the chart's category axis carries an explicit number
    /// format (e.g. a date axis with <c>[$-409]d\-mmm;@</c>) and the underlying cell holds a numeric
    /// or date value, the value is formatted through that code so date-serial categories render as
    /// Excel shows them (1-Jan) instead of the raw serial (44562). Otherwise the cell's own display
    /// text is used unchanged.
    /// </summary>
    private static string FormatCategoryLabel(ChartModel chart, DisplayCell cell)
        => ChartRenderPolicyPlanner.FormatCategoryLabel(chart, cell.RawValue, cell.DisplayText);

    private static bool TryGetChartNumericValue(DisplayCell cell, out double value)
        => ChartRenderPolicyPlanner.TryGetNumericValue(cell.RawValue, cell.DisplayText, out value);

    private static bool IsChartBlank(DisplayCell cell) =>
        cell.RawValue is null or BlankValue || string.IsNullOrWhiteSpace(cell.DisplayText);

    private static LineSeries CreateLineSeries(ChartModel chart, string title, int seriesIndex, WorkbookTheme theme)
    {
        var series = new LineSeries
        {
            Title = IsLegendEntryDeleted(chart, seriesIndex) ? "" : title,
            LabelFormatString = ChartDataLabelFormatter.GetNativeValueLabelFormat(chart, 1),
            LabelMargin = ToLabelMargin(chart.DataLabelPosition),
            YAxisKey = UsesSecondaryAxis(chart, seriesIndex) ? SecondaryYAxisKey : null
        };
        ApplyLineFormat(series, GetSeriesFormat(chart, seriesIndex), theme);
        ApplyNativeDataLabelStyle(series, chart, theme);
        return series;
    }

    /// <summary>
    /// Builds an Excel-matching series color palette from the workbook theme's Accent1–Accent6 colors.
    /// Round 0 = base accent colors, subsequent rounds apply luminance tints to extend past 6 series.
    /// </summary>
    private static IList<OxyColor> BuildExcelSeriesPalette(WorkbookTheme theme)
    {
        var colors = ChartStylePlanner.BuildExcelSeriesPalette(theme);
        var palette = new List<OxyColor>(colors.Length);
        foreach (var color in colors)
        {
            palette.Add(OxyColor.FromRgb(color.R, color.G, color.B));
        }

        return palette;
    }

}
