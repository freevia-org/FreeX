using System.Globalization;
using System.Linq;

using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>
/// Resolves a sheet-hosted <see cref="ChartModel"/> into a portable <see cref="ChartLayoutRequest"/>
/// the <see cref="ChartLayoutEngine"/> can lay out. It mirrors the desktop renderer's cell-lookup and
/// series/category extraction but reads cell values through a small <see cref="ChartCellAccessor"/>
/// delegate so the logic stays UI-free and unit-testable.
/// </summary>
public static class ChartLayoutRequestBuilder
{
    private sealed class DataOnlyTextMeasurer : ITextMeasurer
    {
        public static readonly DataOnlyTextMeasurer Instance = new();

        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) =>
            TextSize.Empty;
    }

    /// <summary>
    /// Resolves the numeric value and display text of a single cell in the chart's data range.
    /// Returns false when the cell is blank/absent.
    /// </summary>
    public delegate bool ChartCellAccessor(uint row, uint col, out double value, out string displayText);

    /// <summary>
    /// Resolves a chart cell while retaining its scalar kind for category number-format policy.
    /// </summary>
    public delegate bool ChartCellValueAccessor(
        uint row,
        uint col,
        out ScalarValue? rawValue,
        out double value,
        out string displayText);

    /// <summary>
    /// Resolves portable chart data without performing pixel layout. Native renderers use this to
    /// consume the same embedded-cache, transpose, category, and series-selection policy as the
    /// portable layout engine while retaining their framework-specific materialization.
    /// </summary>
    public static ChartDataPlan? TryResolveData(ChartModel chart, ChartCellAccessor cellAccessor)
    {
        return ToDataPlan(TryBuildCore(
            chart,
            new PlotRect(0, 0, 1, 1),
            cellAccessor,
            null,
            0,
            DataOnlyTextMeasurer.Instance));
    }

    public static ChartDataPlan? TryResolveData(ChartModel chart, ChartCellValueAccessor cellAccessor)
        => TryResolveData(chart, cellAccessor, 0);

    public static ChartDataPlan? TryResolveData(
        ChartModel chart,
        ChartCellValueAccessor cellValueAccessor,
        double missingScatterXOffset)
    {
        ArgumentNullException.ThrowIfNull(cellValueAccessor);
        ChartCellAccessor numericAccessor =
            (uint row, uint col, out double value, out string displayText) =>
                cellValueAccessor(row, col, out _, out value, out displayText);
        return ToDataPlan(TryBuildCore(
            chart,
            new PlotRect(0, 0, 1, 1),
            numericAccessor,
            cellValueAccessor,
            missingScatterXOffset,
            DataOnlyTextMeasurer.Instance));
    }

    private static ChartDataPlan? ToDataPlan(ChartLayoutRequest? request) =>
        request is null
            ? null
            : new ChartDataPlan
            {
                Categories = request.Categories,
                Series = request.Series,
            };

    /// <summary>
    /// Builds a <see cref="ChartLayoutRequest"/> for <paramref name="chart"/> using
    /// <paramref name="cellAccessor"/> to read its data-range cells and <paramref name="plotArea"/>
    /// (the chart's on-sheet pixel rectangle) as the layout region. Returns null when the chart type
    /// is not laid out by the portable engine.
    /// </summary>
    public static ChartLayoutRequest? TryBuild(
        ChartModel chart,
        PlotRect plotArea,
        ChartCellAccessor cellAccessor,
        ITextMeasurer textMeasurer,
        Sheet? sourceSheet = null,
        Func<int, string?>? seriesNameResolver = null,
        IReadOnlyDictionary<int, ChartSeriesValueData>? seriesValues = null) =>
        TryBuildCore(chart, plotArea, cellAccessor, null, 0, textMeasurer, sourceSheet, seriesNameResolver, seriesValues);

    public static ChartLayoutRequest? TryBuild(
        ChartModel chart,
        PlotRect plotArea,
        ChartCellValueAccessor cellValueAccessor,
        ITextMeasurer textMeasurer,
        Sheet? sourceSheet = null,
        Func<int, string?>? seriesNameResolver = null,
        IReadOnlyDictionary<int, ChartSeriesValueData>? seriesValues = null)
    {
        ArgumentNullException.ThrowIfNull(cellValueAccessor);
        ChartCellAccessor numericAccessor =
            (uint row, uint col, out double value, out string displayText) =>
                cellValueAccessor(row, col, out _, out value, out displayText);
        return TryBuildCore(chart, plotArea, numericAccessor, cellValueAccessor, 0, textMeasurer, sourceSheet, seriesNameResolver, seriesValues);
    }

    private static ChartLayoutRequest? TryBuildCore(
        ChartModel chart,
        PlotRect plotArea,
        ChartCellAccessor cellAccessor,
        ChartCellValueAccessor? cellValueAccessor,
        double missingScatterXOffset,
        ITextMeasurer textMeasurer,
        Sheet? sourceSheet = null,
        Func<int, string?>? seriesNameResolver = null,
        IReadOnlyDictionary<int, ChartSeriesValueData>? seriesValues = null)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(cellAccessor);
        ArgumentNullException.ThrowIfNull(textMeasurer);

        if (!ChartLayoutEngine.IsSupported(chart.Type))
            return null;

        if (chart.Type == ChartType.Stock && chart.StockDataReferences.Count > 0 && seriesValues is not null)
        {
            ChartSeriesValueData? Dimension(StockChartDimension dimension) =>
                seriesValues.GetValueOrDefault((int)dimension);
            var high = Dimension(StockChartDimension.High);
            var low = Dimension(StockChartDimension.Low);
            var close = Dimension(StockChartDimension.Close);
            if (high?.Values is { } highs && low?.Values is { } lows && close?.Values is { } closes)
            {
                // Optional dimensions can be hidden independently of the price series.
                var open = Dimension(StockChartDimension.Open) is { SourceVisible: true } visibleOpen ? visibleOpen : null;
                var volume = Dimension(StockChartDimension.Volume) is { SourceVisible: true } visibleVolume ? visibleVolume : null;
                var requiredVisible = high.SourceVisible && low.SourceVisible && close.SourceVisible;
                var stockCategories = new[] { close, high, low, open, volume }.Select(value => value?.Categories)
                    .FirstOrDefault(labels => labels is { Count: > 0 })
                    ?? Enumerable.Range(1, closes.Count).Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray();
                var stockDates = CompleteDates(seriesValues.Values.Select(value => value.CategoryDatePositions)
                    .FirstOrDefault(values => values is { Count: > 0 }));
                var priceDimensions = open?.Values is null
                    ? new[] { StockChartDimension.High, StockChartDimension.Low, StockChartDimension.Close }
                    : new[] { StockChartDimension.Open, StockChartDimension.High, StockChartDimension.Low, StockChartDimension.Close };
                var names = priceDimensions.Select(dimension =>
                    Dimension(dimension)?.Name is { Length: > 0 } name ? name : dimension.ToString()).ToArray();
                var stockSeries = new ChartSeriesData
                {
                    SeriesIndex = 0, Name = "Stock", Values = closes, DisplayValues = close.DisplayValues,
                    HighValues = highs, LowValues = lows, OpenValues = open?.Values, VolumeValues = volume?.Values,
                    HighDisplayValues = high.DisplayValues, LowDisplayValues = low.DisplayValues,
                    OpenDisplayValues = open?.DisplayValues, VolumeDisplayValues = volume?.DisplayValues,
                    StockVolumeName = volume?.Name ?? (volume is null ? null : "Volume"), StockLegendNames = names
                };
                var visibility = new[] { high, low, close, open, volume }.OfType<ChartSeriesValueData>().ToArray();
                var pointLists = visibility.Where(value => value.VisiblePointIndexes is not null)
                    .Select(value => value.VisiblePointIndexes!).ToArray();
                IReadOnlyList<int>? visiblePoints = null;
                if (pointLists.Length > 0)
                {
                    var common = pointLists[0].ToHashSet();
                    foreach (var points in pointLists.Skip(1)) common.IntersectWith(points);
                    if (common.Count != closes.Count)
                        visiblePoints = common.OrderBy(index => index).ToArray();
                }
                if (visiblePoints is not null)
                {
                    stockSeries = SelectPoints(stockSeries, visiblePoints);
                    stockCategories = visiblePoints.Select(index => index < stockCategories.Count ? stockCategories[index] : "").ToArray();
                    if (stockDates is not null)
                        stockDates = visiblePoints.All(index => index < stockDates.Length)
                            ? visiblePoints.Select(index => stockDates[index]).ToArray() : null;
                }
                return new ChartLayoutRequest
                {
                    Chart = visiblePoints is null ? chart : RemapPointFormats(chart, visiblePoints),
                    Categories = stockCategories, PlotArea = plotArea, TextMeasurer = textMeasurer,
                    CategoryDatePositions = stockDates,
                    SourcePointIndexes = visiblePoints,
                    Series = requiredVisible ? [stockSeries] : [],
                    DataTableRows = chart.DataTable is not null && requiredVisible
                        ? ChartStockDataTablePlanner.Build(chart, stockSeries, stockCategories) : null
                };
            }
        }

        // Named-range and chartEx fallback models use a synthetic range whose shape cannot contain
        // the embedded series; in that case the cache is authoritative and the accessor must not be
        // touched. Cross-sheet direct references retain a compatible real range, so try their live
        // cells first and fall back to the cache only when no numeric source values are available.
        var embeddedSeries = chart.EmbeddedSeriesData;
        var canPreferLiveRange = embeddedSeries is { Count: > 0 } &&
            CanDataRangeRepresentEmbeddedSeries(chart, embeddedSeries);
        if (embeddedSeries is { Count: > 0 } && !canPreferLiveRange)
            return ResolveEmbeddedNames(BuildFromEmbeddedData(chart, embeddedSeries, plotArea, textMeasurer));

        var range = chart.DataRange;
        var startRow = range.Start.Row;
        var endRow = range.End.Row;
        var startCol = range.Start.Col;
        var endCol = range.End.Col;
        if (endRow < startRow || endCol < startCol)
            return null;

        if (chart.SeriesInRows)
        {
            // Excel's "Switch Row/Column": present the transposed range to the extraction below.
            // Virtual (row, col) reads actual (startRow + (col - startCol), startCol + (row - startRow));
            // the start corner is shared so only the end extents swap, and each ROW of the actual
            // range becomes one series (names from the first column, categories from the first row).
            var actual = cellAccessor;
            var baseRow = startRow;
            var baseCol = startCol;
            cellAccessor = (uint row, uint col, out double value, out string displayText) =>
            {
                var source = ChartRenderPolicyPlanner.TransposeCoordinate(row, col, baseRow, baseCol);
                return actual(source.Row, source.Column, out value, out displayText);
            };
            if (cellValueAccessor is not null)
            {
                var actualValueAccessor = cellValueAccessor;
                cellValueAccessor = (
                    uint row,
                    uint col,
                    out ScalarValue? rawValue,
                    out double value,
                    out string displayText) =>
                {
                    var source = ChartRenderPolicyPlanner.TransposeCoordinate(row, col, baseRow, baseCol);
                    return actualValueAccessor(
                        source.Row,
                        source.Column,
                        out rawValue,
                        out value,
                        out displayText);
                };
            }
            (endRow, endCol) = ChartRenderPolicyPlanner.ResolveTransposedEnd(
                startRow,
                startCol,
                endRow,
                endCol);
        }

        var dataStartRow = chart.FirstRowIsHeader ? startRow + 1 : startRow;
        var dataStartCol = chart.FirstColIsCategories ? startCol + 1 : startCol;
        if (dataStartRow > endRow || dataStartCol > endCol)
            return null;

        var categories = ExtractCategories(
            chart,
            cellAccessor,
            cellValueAccessor,
            startCol,
            dataStartRow,
            endRow);
        double[]? categoryDates = null;
        if (chart.FirstColIsCategories && (chart.XAxisIsDateAxis || chart.Type == ChartType.Stock))
        {
            var dates = new List<double?>();
            for (var row = dataStartRow; row <= endRow; row++)
            {
                ScalarValue? raw;
                string text;
                if (cellValueAccessor is not null)
                    cellValueAccessor(row, startCol, out raw, out _, out text);
                else
                    raw = cellAccessor(row, startCol, out var value, out text) ? new NumberValue(value) : null;
                dates.Add(ChartRenderPolicyPlanner.ResolveCategoryDatePosition(chart, raw, text));
                if (row == endRow) break;
            }
            categoryDates = CompleteDates(dates);
        }

        // A single-column stacked progress chart can describe each row as a separate
        // single-cell series. The repeated column mappings identify this shape. Treat
        // the rows as segments of one category, as the Windows renderer does.
        if (chart.Type is ChartType.StackedColumn or ChartType.PercentStackedColumn
                or ChartType.StackedBar or ChartType.PercentStackedBar &&
            categories.Count == 0 && dataStartCol == endCol && endRow > dataStartRow &&
            chart.SeriesColumnMappings.Count > 1 &&
            chart.SeriesColumnMappings.All(mapping => mapping.ValueColumn == dataStartCol))
        {
            var segments = new List<ChartSeriesData>();
            var columnVisible = sourceSheet is null || chart.ShowDataInHiddenRowsAndColumns ||
                !sourceSheet.IsColEffectivelyHidden(dataStartCol);
            for (var row = dataStartRow; row <= endRow; row++)
            {
                var ordinal = checked((int)(row - dataStartRow));
                var index = ordinal < chart.SeriesPlotOrder.Count ? chart.SeriesPlotOrder[ordinal] : ordinal;
                var live = seriesValues?.GetValueOrDefault(index);
                // Each repeated mapping represents one source-row segment. An
                // independently edited reference can move that segment elsewhere.
                var hasValue = false;
                var value = 0d;
                var display = string.Empty;
                if (live?.Values is { } liveValues)
                {
                    if (live.SourceVisible && liveValues.Count > 0 &&
                        (live.VisiblePointIndexes is null || live.VisiblePointIndexes.Contains(0)) &&
                        liveValues[0] is { } liveValue && double.IsFinite(liveValue))
                    {
                        hasValue = true;
                        value = liveValue;
                        display = live.DisplayValues is { Count: > 0 } ? live.DisplayValues[0] : string.Empty;
                    }
                }
                else
                {
                    var visible = columnVisible && (sourceSheet is null || chart.ShowDataInHiddenRowsAndColumns ||
                        !sourceSheet.IsRowEffectivelyHidden(row));
                    hasValue = visible && cellAccessor(row, dataStartCol, out value, out display) && double.IsFinite(value);
                }
                if (hasValue)
                {
                    var name = seriesNameResolver?.Invoke(index);
                    segments.Add(new ChartSeriesData
                    {
                        SeriesIndex = index,
                        Name = !string.IsNullOrEmpty(name) ? name :
                            !string.IsNullOrEmpty(live?.Name) ? live.Name :
                            ResolveSeriesName(chart, cellAccessor, startRow, dataStartCol, index),
                        Values = [value],
                        DisplayValues = [display]
                    });
                }
                if (row == endRow)
                    break;
            }
            string[] singleCategory = [string.Empty];
            // The Windows progress-chart path stacks segments in source-row order
            // and prefers Y bounds for the value axis in either orientation.
            var ordered = segments;
            var segmentChart = chart.ShallowClone();
            if (chart.Type is ChartType.StackedBar or ChartType.PercentStackedBar)
            {
                segmentChart.XAxisMinimum = chart.YAxisMinimum ?? chart.XAxisMinimum;
                segmentChart.XAxisMaximum = chart.YAxisMaximum ?? chart.XAxisMaximum;
            }
            else
            {
                segmentChart.YAxisMinimum = chart.YAxisMinimum ?? chart.XAxisMinimum;
                segmentChart.YAxisMaximum = chart.YAxisMaximum ?? chart.XAxisMaximum;
            }
            return new ChartLayoutRequest
            {
                Chart = segmentChart,
                Categories = singleCategory,
                Series = ordered,
                DataTableRows = chart.DataTable is null ? null : ChartDataTableRowsPlanner.Build(chart, ordered, singleCategory),
                PlotArea = plotArea,
                TextMeasurer = textMeasurer
            };
        }
        var series = chart.Type switch
        {
            ChartType.Scatter => ExtractScatterSeries(
                chart,
                cellAccessor,
                startRow,
                dataStartRow,
                endRow,
                startCol,
                dataStartCol,
                endCol,
                missingScatterXOffset),
            ChartType.Bubble => ExtractBubbleSeries(chart, cellAccessor, startRow, dataStartRow, endRow, startCol, endCol),
            // R117-presentation-chart-stock-ohlc-1: Stock was falling through to the generic
            // ExtractSeries below (one ChartSeriesData PER COLUMN, only Values set), but
            // ChartLayoutEngine.LayoutStock reads a SINGLE series' HighValues/LowValues/OpenValues --
            // those were therefore never populated even for an ordinary (non-fallback) cell-range
            // Stock chart, so LayoutStock's `if (highs is null || lows is null)` guard always hit and
            // every Stock chart rendered with zero StockElements. ExtractStockSeries merges the
            // [Volume]/[Open]/High/Low/Close columns (per chart.StockSubtype, mirroring
            // ChartRenderer.Stock.cs's BuildStockModel column-offset convention) into that one shape.
            ChartType.Stock => ExtractStockSeries(chart, cellAccessor, dataStartRow, endRow, dataStartCol, endCol),
            _ => ExtractSeries(chart, cellAccessor, startRow, dataStartRow, endRow, dataStartCol, endCol),
        };
        ResolveValues(series);
        if (ResolveCategories() is { } liveCategories)
        {
            categories = liveCategories.ToList();
            categoryDates = CompleteDates(seriesValues?.Values.Select(value => value.CategoryDatePositions)
                .FirstOrDefault(values => values is { Count: > 0 }));
        }
        categories = PadCategories(categories, series);
        ResolveNames(series);

        if (TryApplyReferencedVisibility(chart, series, categories, categoryDates, plotArea, textMeasurer, seriesValues, sourceSheet) is { } referenced)
            return referenced;

        // Preserve the original source coordinates while extracting series so that chart XML
        // mappings, stock dimensions and bubble pairs retain their identities. Remove hidden
        // categories and series only after those coordinates have been resolved.
        bool RowVisible(uint row) => sourceSheet is null || chart.ShowDataInHiddenRowsAndColumns ||
            !(chart.SeriesInRows ? sourceSheet.IsColEffectivelyHidden(row - startRow + startCol) : sourceSheet.IsRowEffectivelyHidden(row));
        bool ColumnVisible(uint col) => sourceSheet is null || chart.ShowDataInHiddenRowsAndColumns ||
            !(chart.SeriesInRows ? sourceSheet.IsRowEffectivelyHidden(col - startCol + startRow) : sourceSheet.IsColEffectivelyHidden(col));

        var visibilityFiltered = false;
        var layoutChart = chart;
        IReadOnlyList<int>? sourcePointIndexes = null;
        if (sourceSheet is not null && !chart.ShowDataInHiddenRowsAndColumns)
        {
            var visiblePoints = new List<int>();
            for (var row = dataStartRow; row <= endRow; row++)
            {
                if (RowVisible(row))
                    visiblePoints.Add(checked((int)(row - dataStartRow)));
                if (row == endRow)
                    break;
            }

            visibilityFiltered = visiblePoints.Count != (long)endRow - dataStartRow + 1;
            var visibleSeriesIndexes = new HashSet<int>();
            if (chart.Type == ChartType.Stock)
            {
                // Only the columns used by the stock series determine its visibility.
                var hasVolume = chart.StockSubtype is StockChartSubtype.VolumeHighLowClose or StockChartSubtype.VolumeOpenHighLowClose;
                var hasOpen = chart.StockSubtype is StockChartSubtype.OpenHighLowClose or StockChartSubtype.VolumeOpenHighLowClose ||
                    (!hasVolume && endCol - dataStartCol + 1 >= 4);
                var dimensionCount = 3u + (hasOpen ? 1u : 0u) + (hasVolume ? 1u : 0u);
                var allVisible = true;
                for (var offset = 0u; offset < dimensionCount && offset <= endCol - dataStartCol; offset++)
                    allVisible &= ColumnVisible(dataStartCol + offset);
                if (allVisible)
                    visibleSeriesIndexes.Add(0);
            }
            else if (chart.Type == ChartType.Scatter)
            {
                // Scatter shares the first column as X, even when it is hidden. Match the
                // Y-column indexing used by ExtractScatterSeries before filtering visibility.
                var firstYColumn = (chart.FirstColIsCategories ? startCol : dataStartCol) + 1;
                var seriesStartColumn = chart.FirstColIsCategories ? firstYColumn : dataStartCol;
                for (var col = firstYColumn; col <= endCol; col++)
                {
                    if (ColumnVisible(col) && ChartRenderPolicyPlanner.ShouldRenderSourceColumn(chart, col, seriesStartColumn, endCol))
                        visibleSeriesIndexes.Add(ChartRenderPolicyPlanner.ResolveSeriesIndex(chart, col, seriesStartColumn, endCol));
                    if (col == endCol)
                        break;
                }
            }
            else if (chart.Type == ChartType.Bubble)
            {
                for (var col = startCol + 1; col < endCol; col += 2)
                {
                    if (ColumnVisible(col) && ColumnVisible(col + 1))
                        visibleSeriesIndexes.Add(ChartRenderPolicyPlanner.ResolveSeriesIndex(chart, col, startCol + 1, endCol));
                }
            }
            else
            {
                foreach (var mapping in ChartSeriesColumnPolicy.GetCurrentSeriesColumns(chart, dataStartCol, endCol))
                    if (ColumnVisible(mapping.Column))
                        visibleSeriesIndexes.Add(mapping.SeriesIndex);
            }

            var filteredSeries = series.Where(item => visibleSeriesIndexes.Contains(item.SeriesIndex)).ToList();
            var pointsFiltered = visibilityFiltered;
            visibilityFiltered |= filteredSeries.Count != series.Count;
            series = pointsFiltered
                ? filteredSeries.Select(item => SelectPoints(item, visiblePoints)).ToList()
                : filteredSeries;
            if (pointsFiltered && chart.FirstColIsCategories)
            {
                categories = visiblePoints.Select(index => index < categories.Count ? categories[index] : string.Empty).ToList();
                if (categoryDates is not null)
                    categoryDates = visiblePoints.All(index => index < categoryDates.Length)
                        ? visiblePoints.Select(index => categoryDates[index]).ToArray() : null;
            }
            if (pointsFiltered)
            {
                sourcePointIndexes = visiblePoints;
                layoutChart = RemapPointFormats(chart, visiblePoints);
            }
        }

        if (embeddedSeries is { Count: > 0 } && !visibilityFiltered && !HasNumericSeriesData(series))
            return ResolveEmbeddedNames(BuildFromEmbeddedData(chart, embeddedSeries, plotArea, textMeasurer));

        series = ChartRenderPolicyPlanner.OrderSeriesForDisplay(layoutChart, series).ToList();
        return new ChartLayoutRequest
        {
            Chart = layoutChart,
            Categories = categories,
            CategoryDatePositions = categoryDates,
            Series = series,
            SourcePointIndexes = sourcePointIndexes,
            DataTableRows = chart.DataTable is null ? null : ChartDataTableRowsPlanner.Build(chart, series, categories),
            PlotArea = plotArea,
            TextMeasurer = textMeasurer,
        };

        List<string> PadCategories(IReadOnlyList<string> labels, IReadOnlyList<ChartSeriesData> items)
        {
            var result = labels.ToList();
            if (result.Count > 0 && items.Count > 0)
            {
                var count = items.Max(item => item.Values.Count);
                while (result.Count < count)
                    result.Add(string.Empty);
            }
            return result;
        }

        IReadOnlyList<string>? ResolveCategories() =>
            seriesValues?.Values.Select(value => value.Categories).FirstOrDefault(labels => labels is { Count: > 0 });

        void ResolveValues(IReadOnlyList<ChartSeriesData> items)
        {
            if (seriesValues is null || chart.Type == ChartType.Stock)
                return;
            foreach (var item in items)
            {
                if (!seriesValues.TryGetValue(item.SeriesIndex, out var values))
                    continue;
                if (values.Values is { } points)
                {
                    item.Values = points;
                    item.DisplayValues = values.DisplayValues;
                }
                if (values.XValues is { } xs)
                {
                    item.XValues = xs.Select((value, index) => value ?? index).ToArray();
                    item.XDisplayValues = null;
                }
                if (values.SizeValues is { } sizes)
                {
                    item.SizeValues = sizes;
                    item.SizeDisplayValues = null;
                }
            }
        }

        void ResolveNames(IReadOnlyList<ChartSeriesData> items)
        {
            if (seriesNameResolver is null)
                return;
            if (chart.Type == ChartType.Stock)
            {
                // Stock combines the price dimensions into one plotted series. Imported caches
                // retain the original XML indexes even when they are non-contiguous.
                if (items.Count == 0 || items[0].StockLegendNames is not { } stockNames)
                    return;
                if (items[0].VolumeValues is not null && seriesNameResolver(-1) is { Length: > 0 } volumeName)
                    items[0].StockVolumeName = volumeName;
                var names = stockNames.ToArray();
                var cached = chart.EmbeddedSeriesData;
                var offset = chart.StockSubtype is StockChartSubtype.VolumeHighLowClose or StockChartSubtype.VolumeOpenHighLowClose ? 1 : 0;
                for (var i = 0; i < names.Length; i++)
                {
                    var index = i < chart.StockPriceSeriesIndexes.Count ? chart.StockPriceSeriesIndexes[i]
                        : cached is { Count: > 0 } && i < cached.Count ? cached[i].SeriesIndex : i + offset;
                    if (seriesNameResolver(index) is { Length: > 0 } name)
                        names[i] = name;
                }
                items[0].StockLegendNames = names;
                return;
            }
            foreach (var item in items)
                if (seriesNameResolver(item.SeriesIndex) is { Length: > 0 } name)
                    item.Name = name;
        }

        ChartLayoutRequest ResolveEmbeddedNames(ChartLayoutRequest request)
        {
            request = request.WithSeries(ChartRenderPolicyPlanner.OrderSeriesForDisplay(request.Chart, request.Series));
            ResolveValues(request.Series);
            ResolveNames(request.Series);
            var labels = PadCategories(ResolveCategories() ?? request.Categories, request.Series);
            var dates = ResolveCategories() is null ? request.CategoryDatePositions :
                CompleteDates(seriesValues?.Values.Select(value => value.CategoryDatePositions)
                    .FirstOrDefault(values => values is { Count: > 0 }));
            if (TryApplyReferencedVisibility(chart, request.Series, labels, dates, plotArea, textMeasurer, seriesValues, null) is { } referenced)
                return referenced;
            return new ChartLayoutRequest
            {
                Chart = request.Chart, Categories = labels, Series = request.Series,
                CategoryDatePositions = ResolveCategories() is null ? request.CategoryDatePositions :
                    CompleteDates(seriesValues?.Values.Select(value => value.CategoryDatePositions)
                        .FirstOrDefault(values => values is { Count: > 0 })),
                PlotArea = request.PlotArea, TextMeasurer = request.TextMeasurer,
                SourcePointIndexes = request.SourcePointIndexes,
                DataTableRows = chart.DataTable is null ? null : ChartDataTableRowsPlanner.Build(chart, request.Series, labels)
            };
        }
    }

    // Independent series can refer to different sheets and differently hidden rows or columns.
    // Independent references can override the original rectangle's visibility.
    // Keep shared category positions where at least one series is visible.
    private static ChartLayoutRequest? TryApplyReferencedVisibility(
        ChartModel chart, IReadOnlyList<ChartSeriesData> series, IReadOnlyList<string> categories,
        double[]? dates, PlotRect plotArea, ITextMeasurer measurer,
        IReadOnlyDictionary<int, ChartSeriesValueData>? values, Sheet? sourceSheet)
    {
        if (chart.Type == ChartType.Stock || chart.ShowDataInHiddenRowsAndColumns || values is null || series.Count == 0 ||
            !series.Any(item => values.TryGetValue(item.SeriesIndex, out var data) &&
                data.Values is not null && data.VisiblePointIndexes is not null))
            return null;

        var visibility = new Dictionary<int, ChartSeriesValueData>();
        foreach (var item in series)
        {
            if (values.TryGetValue(item.SeriesIndex, out var data) &&
                data.Values is not null && data.VisiblePointIndexes is not null)
            {
                visibility[item.SeriesIndex] = data;
                continue;
            }

            // A chart can mix independently edited series with the original rectangle.
            // Resolve the remaining ordinary series from that rectangle's physical coordinates.
            if (sourceSheet is null || chart.Type is ChartType.Scatter or ChartType.Bubble or ChartType.Stock)
                return null;
            var range = chart.DataRange;
            bool sourceVisible;
            uint firstPoint;
            if (chart.SeriesInRows)
            {
                var row = range.Start.Row + (chart.FirstColIsCategories ? 1u : 0u) + (uint)item.SeriesIndex;
                sourceVisible = !sourceSheet.IsRowEffectivelyHidden(row);
                firstPoint = range.Start.Col + (chart.FirstRowIsHeader ? 1u : 0u);
            }
            else
            {
                var firstCol = range.Start.Col + (chart.FirstColIsCategories ? 1u : 0u);
                var column = ChartSeriesColumnPolicy.GetCurrentSeriesColumns(chart, firstCol, range.End.Col)
                    .FirstOrDefault(mapping => mapping.SeriesIndex == item.SeriesIndex);
                if (column.Column == 0) return null;
                sourceVisible = !sourceSheet.IsColEffectivelyHidden(column.Column);
                firstPoint = range.Start.Row + (chart.FirstRowIsHeader ? 1u : 0u);
            }
            var points = Enumerable.Range(0, item.Values.Count).Where(index => chart.SeriesInRows
                ? !sourceSheet.IsColEffectivelyHidden(firstPoint + (uint)index)
                : !sourceSheet.IsRowEffectivelyHidden(firstPoint + (uint)index)).ToArray();
            visibility[item.SeriesIndex] = new(item.Values, item.DisplayValues,
                VisiblePointIndexes: points, SourceVisible: sourceVisible);
        }

        var visibleSeries = series.Where(item => visibility[item.SeriesIndex].SourceVisible).ToArray();
        var pointCount = series.Max(item => item.Values.Count);
        var visible = visibleSeries.Select(item => visibility[item.SeriesIndex].VisiblePointIndexes!.ToHashSet()).ToArray();
        var indexes = Enumerable.Range(0, pointCount).Where(index => visible.Any(set => set.Contains(index))).ToArray();
        for (var i = 0; i < visibleSeries.Length; i++)
        {
            var item = visibleSeries[i];
            var allowed = visible[i];
            item.Values = item.Values.Select((value, index) => allowed.Contains(index) ? value : null).ToArray();
            if (item.DisplayValues is { } display)
                item.DisplayValues = display.Select((value, index) => allowed.Contains(index) ? value : "").ToArray();
        }

        var removedPoints = indexes.Length != pointCount;
        var plotted = removedPoints ? visibleSeries.Select(item => SelectPoints(item, indexes)).ToArray() : visibleSeries;
        var labels = removedPoints ? indexes.Select(index => index < categories.Count ? categories[index] : "").ToArray() : categories;
        var plottedDates = removedPoints && dates is not null
            ? indexes.All(index => index < dates.Length) ? indexes.Select(index => dates[index]).ToArray() : null
            : dates;
        var layoutChart = removedPoints ? RemapPointFormats(chart, indexes) : chart;
        plotted = ChartRenderPolicyPlanner.OrderSeriesForDisplay(layoutChart, plotted).ToArray();
        return new ChartLayoutRequest
        {
            Chart = layoutChart, Categories = labels, CategoryDatePositions = plottedDates,
            Series = plotted, SourcePointIndexes = removedPoints ? indexes : null,
            PlotArea = plotArea, TextMeasurer = measurer,
            DataTableRows = chart.DataTable is null ? null : ChartDataTableRowsPlanner.Build(chart, plotted, labels)
        };
    }

    private static double[]? CompleteDates(IReadOnlyList<double?>? dates) =>
        dates is { Count: > 0 } && dates.All(value => value is { } number && double.IsFinite(number))
            ? dates.Select(value => value!.Value).ToArray() : null;

    private static ChartModel RemapPointFormats(ChartModel chart, IReadOnlyList<int> visiblePoints)
    {
        // Layout uses contiguous category positions. Remap point overrides to those positions
        // on a rendering-only copy, leaving the workbook's chart definition unchanged.
        var positions = visiblePoints.Select((source, position) => (source, position))
            .ToDictionary(item => item.source, item => item.position);
        var copy = chart.ShallowClone();
        copy.PointDataLabelFormats = chart.PointDataLabelFormats
            .Where(item => positions.ContainsKey(item.PointIndex))
            .Select(item => item with { PointIndex = positions[item.PointIndex] }).ToList();
        copy.PointFillColors = chart.PointFillColors
            .Where(item => positions.ContainsKey(item.PointIndex))
            .Select(item => item with { PointIndex = positions[item.PointIndex] }).ToList();
        copy.PointMarkerFormats = chart.PointMarkerFormats
            .Where(item => positions.ContainsKey(item.PointIndex))
            .Select(item => item with { PointIndex = positions[item.PointIndex] }).ToList();
        copy.RangeDataLabels = chart.RangeDataLabels
            .Where(item => positions.ContainsKey(item.PointIndex))
            .Select(item => item with { PointIndex = positions[item.PointIndex] }).ToList();
        copy.ExplodedSlices = chart.ExplodedSlices
            .Where(item => positions.ContainsKey(item.PointIndex))
            .Select(item => item with { PointIndex = positions[item.PointIndex] }).ToList();
        if (ChartTypeSupport.IsPieFamily(chart.Type))
        {
            copy.LegendEntries = chart.LegendEntries
                .Where(item => positions.ContainsKey(item.Index))
                .Select(item => item with { Index = positions[item.Index] }).ToList();
        }
        copy.OfPieCustomSplitPoints = chart.OfPieCustomSplitPoints
            .Where(positions.ContainsKey).Select(index => positions[index]).ToList();
        copy.WaterfallTotalPointIndices = chart.WaterfallTotalPointIndices?
            .Where(positions.ContainsKey).Select(index => positions[index]).ToList();
        return copy;
    }

    private static ChartSeriesData SelectPoints(ChartSeriesData series, IReadOnlyList<int> indexes)
    {
        IReadOnlyList<T>? Select<T>(IReadOnlyList<T>? values) =>
            values is null ? null : indexes.Where(index => index < values.Count).Select(index => values[index]).ToArray();

        return new ChartSeriesData
        {
            SeriesIndex = series.SeriesIndex,
            Name = series.Name,
            Values = Select(series.Values)!,
            DisplayValues = Select(series.DisplayValues),
            XValues = Select(series.XValues),
            XDisplayValues = Select(series.XDisplayValues),
            SizeValues = Select(series.SizeValues),
            SizeDisplayValues = Select(series.SizeDisplayValues),
            VolumeValues = Select(series.VolumeValues),
            VolumeDisplayValues = Select(series.VolumeDisplayValues),
            HighDisplayValues = Select(series.HighDisplayValues),
            LowDisplayValues = Select(series.LowDisplayValues),
            OpenDisplayValues = Select(series.OpenDisplayValues),
            StockVolumeName = series.StockVolumeName,
            HighValues = Select(series.HighValues),
            LowValues = Select(series.LowValues),
            OpenValues = Select(series.OpenValues),
            StockLegendNames = series.StockLegendNames,
        };
    }

    internal static bool CanDataRangeRepresentEmbeddedSeries(
        ChartModel chart,
        IReadOnlyList<ChartEmbeddedSeriesData> embeddedSeries)
    {
        var rowCount = (ulong)chart.DataRange.End.Row - chart.DataRange.Start.Row + 1;
        var columnCount = (ulong)chart.DataRange.End.Col - chart.DataRange.Start.Col + 1;
        if (chart.SeriesInRows)
            (rowCount, columnCount) = (columnCount, rowCount);

        var dataRowCount = rowCount - (chart.FirstRowIsHeader ? 1UL : 0UL);
        var dataColumnCount = columnCount - (chart.FirstColIsCategories ? 1UL : 0UL);
        if (dataRowCount == 0 || dataColumnCount == 0)
            return false;

        var requiredPointCount = 0;
        foreach (var embedded in embeddedSeries)
            requiredPointCount = Math.Max(requiredPointCount, embedded.Values.Count);

        return dataRowCount >= (ulong)requiredPointCount &&
            dataColumnCount >= (ulong)embeddedSeries.Count;
    }

    private static bool HasNumericSeriesData(IReadOnlyList<ChartSeriesData> series)
    {
        foreach (var item in series)
        {
            foreach (var value in item.Values)
            {
                if (value.HasValue)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Builds a <see cref="ChartLayoutRequest"/> directly from <see cref="ChartModel.EmbeddedSeriesData"/>,
    /// bypassing the cell accessor entirely. Used when the chart's series formulas are unresolvable
    /// named ranges (or unreachable cross-sheet references) but the chart XML carries embedded
    /// <c>&lt;c:numCache&gt;</c>/<c>&lt;c:strCache&gt;</c> values -- see the r113 note in
    /// <see cref="TryBuild"/>. Every <see cref="ChartLayoutEngine.Layout"/> branch consumes the same
    /// <see cref="ChartSeriesData"/>/category shape produced here, so this one accessor covers the
    /// whole chart-type family rather than special-casing each layout branch.
    /// </summary>
    private static ChartLayoutRequest BuildFromEmbeddedData(
        ChartModel chart,
        List<ChartEmbeddedSeriesData> embeddedSeries,
        PlotRect plotArea,
        ITextMeasurer textMeasurer)
    {
        // R117-presentation-chart-stock-ohlc-1: a Stock chart's embedded data is a LIST of
        // per-dimension series (one entry per Open/High/Low/Close <c:ser>, in that fixed OOXML
        // document order -- see XlsxChartPartReader.Line.cs), not one entry per plotted series like
        // every other chart type. Merge it into the single High/Low/Open/Close-shaped
        // ChartSeriesData LayoutStock expects instead of falling through to the generic per-entry
        // loop below (which only ever set Values, leaving HighValues/LowValues null and producing a
        // blank chart exactly like the live-range ExtractSeries gap this round also fixed).
        if (chart.Type == ChartType.Stock)
            return BuildStockRequestFromEmbeddedData(chart, embeddedSeries, plotArea, textMeasurer);

        // Categories are shared across series in the model (one axis), but each embedded series
        // carries its own cached copy (they read the same <c:cat>/<c:xVal> formula), and a series
        // whose own cache was truncated/short can still disagree with a sibling's -- e.g. series 0
        // cached only 2 categories while series 1's cache (or its Values) run to 5. Every
        // ChartLayoutEngine label lookup guards with `i < request.Categories.Count`, but several
        // geometry loops (see LayoutStackedColumns/LayoutStackedBars/LayoutClusteredBars/
        // StackedTotals's `i < series.Values.Count && i < categoryCount`, and ResolveCategoryCount's
        // own "Categories.Count wins when non-zero") use request.Categories.Count as the
        // authoritative point count too -- so picking a too-short cache doesn't just mislabel the
        // extra points, it can silently drop them from the plotted geometry. Use the LONGEST
        // non-empty cache across all series so the axis covers every series' points; this can only
        // add correctly-labelled category slots versus the old first-non-empty pick, never remove
        // any that were already covered.
        var categories = embeddedSeries
            .Select(s => s.Categories)
            .Where(c => c.Count > 0)
            .OrderByDescending(c => c.Count)
            .FirstOrDefault()?.ToList() ?? [];

        // Scatter AND Bubble both read their embedded data with categoryContainerName "xVal" (see
        // XlsxChartPartReader.Scatter.cs and XlsxChartPartReader.PieBubble.cs's TryReadBubbleChart),
        // so for either type this series' own Categories are its X values as formatted numeric
        // strings, not axis labels.
        var usesXValCache = chart.Type is ChartType.Scatter or ChartType.Bubble;
        var series = new List<ChartSeriesData>(embeddedSeries.Count);
        foreach (var embedded in embeddedSeries)
        {
            IReadOnlyList<double>? xValues = null;
            if (usesXValCache)
            {
                // A point whose cached text doesn't parse falls back to its positional index,
                // matching ExtractScatterSeries/ExtractBubbleSeries.
                var xs = new double[embedded.Values.Count];
                for (var i = 0; i < xs.Length; i++)
                {
                    var text = i < embedded.Categories.Count ? embedded.Categories[i] : null;
                    // r552: IsFinite as well. This path parses the chart part's CACHED TEXT, which is
                    // file-controlled, unlike the live-cell path beside it (cell values cannot be
                    // non-finite -- the evaluator returns #NUM! instead). An overflowing cached
                    // value parses successfully, so it did NOT take the fallback the comment above
                    // describes; a point that cannot be used falls back to its index, which is what
                    // this line already does for text that fails to parse at all.
                    xs[i] = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                        && double.IsFinite(x)
                        ? x
                        : i;
                }

                xValues = xs;
            }

            // R117-io-chart-embedded-bubble-size-1: XlsxChartPartReader.PieBubble.cs now captures
            // the series' cached <c:bubbleSize> numCache into embedded.SizeValues, so a Bubble chart
            // reaching this fallback path renders real per-point sizes instead of always falling
            // back to the default/minimum radius (see ExtractBubbleSeries's live-cell-range
            // equivalent, which reads its size column the same way).
            series.Add(new ChartSeriesData
            {
                SeriesIndex = embedded.SeriesIndex,
                Name = embedded.SeriesName,
                Values = embedded.Values,
                XValues = xValues,
                XDisplayValues = usesXValCache ? embedded.Categories : null,
                SizeValues = chart.Type == ChartType.Bubble ? embedded.SizeValues : null,
            });
        }

        return new ChartLayoutRequest
        {
            Chart = chart,
            Categories = usesXValCache ? [] : categories,
            Series = series,
            DataTableRows = chart.DataTable is null ? null : ChartDataTableRowsPlanner.Build(chart, series, categories),
            PlotArea = plotArea,
            TextMeasurer = textMeasurer,
        };
    }

    /// <summary>
    /// Merges a Stock chart's embedded-fallback series list -- one <see cref="ChartEmbeddedSeriesData"/>
    /// per Open/High/Low/Close <c>&lt;c:ser&gt;</c>, in that fixed document order (see
    /// <c>XlsxChartPartReader.Line.cs</c>'s <c>TryReadLineLikeChart</c>, which the Stock reader reuses) --
    /// into the single High/Low/Open/Close-shaped <see cref="ChartSeriesData"/>
    /// <see cref="ChartLayoutEngine"/>'s <c>LayoutStock</c> expects. Mirrors
    /// <c>ChartRenderer.Stock.cs</c>'s <c>BuildStockModel</c> column-offset convention (using
    /// <see cref="ChartModel.StockSubtype"/> to tell Open-High-Low-Close from plain High-Low-Close),
    /// except there is no live volume column to fold in here: the volume bar series lives in a
    /// separate <c>&lt;c:barChart&gt;</c> the embedded-cache fallback never captures (only the
    /// <c>&lt;c:stockChart&gt;</c> OHLC series get read into <see cref="ChartModel.EmbeddedSeriesData"/>).
    /// The stock reader attaches the separate <c>&lt;c:barChart&gt;</c> cache to the first embedded
    /// dimension's <see cref="ChartEmbeddedSeriesData.StockVolumeValues"/> field.
    /// </summary>
    private static ChartLayoutRequest BuildStockRequestFromEmbeddedData(
        ChartModel chart,
        List<ChartEmbeddedSeriesData> embeddedSeries,
        PlotRect plotArea,
        ITextMeasurer textMeasurer)
    {
        var categories = embeddedSeries
            .Select(s => s.Categories)
            .Where(c => c.Count > 0)
            .OrderByDescending(c => c.Count)
            .FirstOrDefault()?.ToList() ?? [];

        var hasOpenColumn = chart.StockSubtype is StockChartSubtype.OpenHighLowClose or StockChartSubtype.VolumeOpenHighLowClose
            || embeddedSeries.Count >= 4;

        List<ChartSeriesData> series;
        if (embeddedSeries.Count < 3)
        {
            series = [];
        }
        else
        {
            var index = 0;
            var opens = hasOpenColumn ? embeddedSeries[index++].Values : null;
            var highs = embeddedSeries[index++].Values;
            var lows = embeddedSeries[index++].Values;
            var closes = embeddedSeries[index].Values;

            series =
            [
                new ChartSeriesData
                {
                    SeriesIndex = 0,
                    Name = "Stock",
                    Values = closes,
                    HighValues = highs,
                    LowValues = lows,
                    OpenValues = opens,
                    VolumeValues = embeddedSeries[0].StockVolumeValues,
                    StockVolumeName = embeddedSeries[0].StockVolumeName,
                    StockLegendNames = embeddedSeries.Take(hasOpenColumn ? 4 : 3)
                        .Select((item, position) => !string.IsNullOrWhiteSpace(item.SeriesName)
                            ? item.SeriesName!
                            : (hasOpenColumn ? new[] { "Open", "High", "Low", "Close" } : new[] { "High", "Low", "Close" })[position])
                        .ToArray(),
                }
            ];
        }

        return new ChartLayoutRequest
        {
            Chart = chart,
            Categories = categories,
            Series = series,
            DataTableRows = chart.DataTable is null ? null
                : series.Count > 0 ? ChartStockDataTablePlanner.Build(chart, series[0], categories) : [],
            PlotArea = plotArea,
            TextMeasurer = textMeasurer,
        };
    }

    private static List<string> ExtractCategories(
        ChartModel chart,
        ChartCellAccessor cellAccessor,
        ChartCellValueAccessor? cellValueAccessor,
        uint categoryCol,
        uint dataStartRow,
        uint endRow)
    {
        if (!chart.FirstColIsCategories)
            return [];

        var categories = new List<string>((int)Math.Min(endRow - dataStartRow + 1, int.MaxValue));
        for (var r = dataStartRow; r <= endRow; r++)
        {
            // Categories are label text — keep the display text regardless of whether the cell also
            // carries a numeric value.
            ScalarValue? rawValue = null;
            double numericValue;
            string text;
            var hasNumericValue = cellValueAccessor is not null
                ? cellValueAccessor(r, categoryCol, out rawValue, out numericValue, out text)
                : cellAccessor(r, categoryCol, out numericValue, out text);
            if (cellValueAccessor is null)
                rawValue = hasNumericValue ? new NumberValue(numericValue) : null;

            categories.Add(ChartRenderPolicyPlanner.FormatCategoryLabel(
                chart,
                rawValue,
                text));
        }

        return categories;
    }

    private static List<ChartSeriesData> ExtractSeries(
        ChartModel chart,
        ChartCellAccessor cellAccessor,
        uint startRow,
        uint dataStartRow,
        uint endRow,
        uint dataStartCol,
        uint endCol)
    {
        var columns = ChartSeriesColumnPolicy.GetCurrentSeriesColumns(chart, dataStartCol, endCol);
        var series = new List<ChartSeriesData>(columns.Count);
        foreach (var column in columns)
        {
            var col = column.Column;
            var seriesIndex = column.SeriesIndex;
            var values = new List<double?>((int)Math.Min(endRow - dataStartRow + 1, int.MaxValue));
            var displayValues = new List<string>(values.Capacity);
            for (var r = dataStartRow; r <= endRow; r++)
            {
                if (cellAccessor(r, col, out var v, out var displayText))
                {
                    values.Add(v);
                    displayValues.Add(displayText);
                }
                else
                {
                    values.Add(null);
                    displayValues.Add(displayText);
                }
            }

            series.Add(new ChartSeriesData
            {
                SeriesIndex = seriesIndex,
                Name = ResolveSeriesName(chart, cellAccessor, startRow, col, seriesIndex),
                Values = values,
                DisplayValues = displayValues,
            });
        }

        return series;
    }

    private static List<ChartSeriesData> ExtractScatterSeries(
        ChartModel chart,
        ChartCellAccessor cellAccessor,
        uint startRow,
        uint dataStartRow,
        uint endRow,
        uint startCol,
        uint dataStartCol,
        uint endCol,
        double missingXOffset)
    {
        // Scatter: the X values come from the first column (the category column when
        // FirstColIsCategories, otherwise the first data column), each later column is a Y series.
        var xCol = chart.FirstColIsCategories ? startCol : dataStartCol;
        var pointCapacity = (int)Math.Min(endRow - dataStartRow + 1, int.MaxValue);

        var xValues = new List<double>(pointCapacity);
        var xDisplay = new List<string>(pointCapacity);
        var rowOffset = 0;
        for (var r = dataStartRow; r <= endRow; r++, rowOffset++)
        {
            var found = cellAccessor(r, xCol, out var x, out var display);
            xValues.Add(found ? x : rowOffset + missingXOffset);
            xDisplay.Add(found ? display : string.Empty);
        }

        var series = new List<ChartSeriesData>();
        var firstYColumn = xCol + 1;
        var seriesStartColumn = chart.FirstColIsCategories ? firstYColumn : dataStartCol;
        for (var col = firstYColumn; col <= endCol; col++)
        {
            if (!ChartRenderPolicyPlanner.ShouldRenderSourceColumn(chart, col, seriesStartColumn, endCol))
                continue;

            var seriesIndex = ChartRenderPolicyPlanner.ResolveSeriesIndex(chart, col, seriesStartColumn, endCol);
            var values = new List<double?>(pointCapacity);
            var displayValues = new List<string>(pointCapacity);
            for (var r = dataStartRow; r <= endRow; r++)
            {
                if (cellAccessor(r, col, out var y, out var displayText))
                {
                    values.Add(y);
                    displayValues.Add(displayText);
                }
                else
                {
                    values.Add(null);
                    displayValues.Add(string.Empty);
                }
            }

            series.Add(new ChartSeriesData
            {
                SeriesIndex = seriesIndex,
                Name = ResolveSeriesName(chart, cellAccessor, startRow, col, seriesIndex),
                Values = values,
                DisplayValues = displayValues,
                XValues = xValues,
                XDisplayValues = xDisplay,
            });
        }

        return series;
    }

    private static List<ChartSeriesData> ExtractBubbleSeries(
        ChartModel chart,
        ChartCellAccessor cellAccessor,
        uint startRow,
        uint dataStartRow,
        uint endRow,
        uint startCol,
        uint endCol)
    {
        // Bubble deliberately ignores FirstColIsCategories -- the first column of the data range is
        // ALWAYS the shared X column (mirrors ChartRenderer.Bubble.cs's BuildBubbleModel, which reads
        // the unshifted startCol rather than the FirstColIsCategories-shifted dataStartCol other chart
        // types use here). Each subsequent (Y, Size) column pair becomes one series: yCol = xCol+1,
        // xCol+3, xCol+5, ... paired with the following size column.
        var xCol = startCol;
        var pointCapacity = (int)Math.Min(endRow - dataStartRow + 1, int.MaxValue);

        var xValues = new List<double>(pointCapacity);
        var xDisplay = new List<string>(pointCapacity);
        var rowOffset = 0;
        for (var r = dataStartRow; r <= endRow; r++, rowOffset++)
        {
            var found = cellAccessor(r, xCol, out var x, out var display);
            xValues.Add(found ? x : rowOffset);
            xDisplay.Add(found ? display : string.Empty);
        }

        var series = new List<ChartSeriesData>();
        for (var yCol = xCol + 1; yCol <= endCol; yCol += 2)
        {
            var sizeCol = yCol + 1;
            if (sizeCol > endCol)
                break;

            if (!ChartRenderPolicyPlanner.ShouldRenderSourceColumn(chart, yCol, xCol + 1, endCol))
                continue;

            var seriesIndex = ChartRenderPolicyPlanner.ResolveSeriesIndex(chart, yCol, xCol + 1, endCol);

            var values = new List<double?>(pointCapacity);
            var sizes = new List<double?>(pointCapacity);
            var displayValues = new List<string>(pointCapacity);
            var sizeDisplay = new List<string>(pointCapacity);
            for (var r = dataStartRow; r <= endRow; r++)
            {
                var hasY = cellAccessor(r, yCol, out var y, out var yText);
                var hasSize = cellAccessor(r, sizeCol, out var size, out var sizeText);
                values.Add(hasY ? y : null);
                sizes.Add(hasSize ? size : null);
                displayValues.Add(hasY ? yText : string.Empty);
                sizeDisplay.Add(hasSize ? sizeText : string.Empty);
            }

            series.Add(new ChartSeriesData
            {
                SeriesIndex = seriesIndex,
                Name = ResolveSeriesName(chart, cellAccessor, startRow, yCol, seriesIndex),
                Values = values,
                DisplayValues = displayValues,
                XValues = xValues,
                XDisplayValues = xDisplay,
                SizeValues = sizes,
                SizeDisplayValues = sizeDisplay,
            });
        }

        return series;
    }

    /// <summary>
    /// Builds the single High/Low/Open/Close-shaped series <see cref="ChartLayoutEngine"/>'s
    /// <c>LayoutStock</c> expects from an ordinary (live) cell-range Stock chart's data columns.
    /// R117-presentation-chart-stock-ohlc-1: mirrors <c>ChartRenderer.Stock.cs</c>'s
    /// <c>BuildStockModel</c> column-offset convention exactly (volume column, if any, first; then
    /// Open, if any; then High, Low, Close) so the two renderers agree on which physical column is
    /// which OHLC dimension for the same chart.
    /// </summary>
    private static List<ChartSeriesData> ExtractStockSeries(
        ChartModel chart,
        ChartCellAccessor cellAccessor,
        uint dataStartRow,
        uint endRow,
        uint dataStartCol,
        uint endCol)
    {
        var valueColumnCount = endCol >= dataStartCol ? endCol - dataStartCol + 1 : 0;
        var hasVolumeColumn = chart.StockSubtype is StockChartSubtype.VolumeHighLowClose or StockChartSubtype.VolumeOpenHighLowClose;
        var hasOpenColumn = chart.StockSubtype is StockChartSubtype.OpenHighLowClose or StockChartSubtype.VolumeOpenHighLowClose ||
                            (!hasVolumeColumn && valueColumnCount >= 4);
        var volumeOffset = hasVolumeColumn ? 1u : 0u;
        var requiredValueColumns = volumeOffset + (hasOpenColumn ? 4u : 3u);
        if (valueColumnCount < requiredValueColumns)
            return [];

        var openCol = hasOpenColumn ? dataStartCol + volumeOffset : (uint?)null;
        var highCol = dataStartCol + volumeOffset + (hasOpenColumn ? 1u : 0u);
        var lowCol = highCol + 1;
        var closeCol = highCol + 2;
        if (closeCol > endCol)
            return [];

        var pointCapacity = (int)Math.Min(endRow - dataStartRow + 1, int.MaxValue);
        var highs = new List<double?>(pointCapacity);
        var lows = new List<double?>(pointCapacity);
        var closes = new List<double?>(pointCapacity);
        List<double?>? opens = openCol is null ? null : new List<double?>(pointCapacity);
        List<double?>? volumes = hasVolumeColumn ? new List<double?>(pointCapacity) : null;
        var highDisplay = new List<string>(pointCapacity);
        var lowDisplay = new List<string>(pointCapacity);
        var closeDisplay = new List<string>(pointCapacity);
        List<string>? openDisplay = opens is null ? null : new List<string>(pointCapacity);
        List<string>? volumeDisplay = volumes is null ? null : new List<string>(pointCapacity);

        void ReadDimension(uint row, uint column, List<double?> values, List<string> display)
        {
            var found = cellAccessor(row, column, out var value, out var text);
            values.Add(found ? value : null);
            display.Add(found ? text : string.Empty);
        }

        for (var r = dataStartRow; r <= endRow; r++)
        {
            if (volumes is not null)
                ReadDimension(r, dataStartCol, volumes, volumeDisplay!);
            ReadDimension(r, highCol, highs, highDisplay);
            ReadDimension(r, lowCol, lows, lowDisplay);
            ReadDimension(r, closeCol, closes, closeDisplay);
            if (openCol is { } oc)
                ReadDimension(r, oc, opens!, openDisplay!);
        }

        var legendNames = new List<string>(4);
        var headerRow = dataStartRow > 0 ? dataStartRow - 1 : 0;
        void AddName(uint? column, string fallback)
        {
            if (column is not { } col)
                return;
            var name = fallback;
            if (chart.FirstRowIsHeader && cellAccessor(headerRow, col, out _, out var header) && !string.IsNullOrWhiteSpace(header))
                name = header;
            else if (chart.FirstRowIsHeader)
            {
                cellAccessor(headerRow, col, out _, out var text);
                if (!string.IsNullOrWhiteSpace(text))
                    name = text;
            }

            legendNames.Add(name);
        }

        string ResolveVolumeName()
        {
            if (chart.FirstRowIsHeader)
            {
                cellAccessor(headerRow, dataStartCol, out _, out var text);
                if (!string.IsNullOrWhiteSpace(text))
                    return text;
            }
            return "Volume";
        }

        AddName(openCol, "Open");
        AddName(highCol, "High");
        AddName(lowCol, "Low");
        AddName(closeCol, "Close");

        return
        [
            new ChartSeriesData
            {
                SeriesIndex = 0,
                Name = "Stock",
                Values = closes,
                DisplayValues = closeDisplay,
                HighDisplayValues = highDisplay,
                LowDisplayValues = lowDisplay,
                OpenDisplayValues = openDisplay,
                VolumeDisplayValues = volumeDisplay,
                HighValues = highs,
                LowValues = lows,
                OpenValues = opens,
                VolumeValues = volumes,
                StockVolumeName = hasVolumeColumn ? ResolveVolumeName() : null,
                StockLegendNames = legendNames,
            }
        ];
    }

    private static string ResolveSeriesName(
        ChartModel chart,
        ChartCellAccessor cellAccessor,
        uint headerRow,
        uint col,
        int seriesIndex)
    {
        if (chart.FirstRowIsHeader)
        {
            cellAccessor(headerRow, col, out _, out var header);
            if (!string.IsNullOrEmpty(header))
                return header;
        }

        return string.Create(CultureInfo.InvariantCulture, $"Series {seriesIndex + 1}");
    }
}
