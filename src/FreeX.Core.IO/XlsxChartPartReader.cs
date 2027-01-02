using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

public static partial class XlsxChartPartReader
{
    private static readonly XNamespace ChartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    public static bool TryReadSupportedChart(XDocument chartXml, SheetId sheetId, out ChartModel chart) =>
        TryReadSupportedChart(chartXml, sheetId, fallbackDataRange: null, sheetNameResolver: null, out chart);

    public static bool TryReadSupportedChart(
        XDocument chartXml,
        SheetId sheetId,
        GridRange? fallbackDataRange,
        out ChartModel chart) =>
        TryReadSupportedChart(chartXml, sheetId, fallbackDataRange, sheetNameResolver: null, out chart);

    public static bool TryReadSupportedChart(
        XDocument chartXml,
        SheetId sheetId,
        GridRange? fallbackDataRange,
        IReadOnlyDictionary<string, SheetId>? sheetNameResolver,
        out ChartModel chart)
    {
        chart = new ChartModel();
        var plotArea = FindPlotArea(chartXml);
        var barCharts = FindChartElements(plotArea, "barChart");
        var barChart = FirstChartElement(barCharts);
        var lineCharts = FindChartElements(plotArea, "lineChart");
        var lineChart = FirstChartElement(lineCharts);
        var threeDLineCharts = FindChartElements(plotArea, "line3DChart");
        var threeDLineChart = FirstChartElement(threeDLineCharts);
        var scatterCharts = FindChartElements(plotArea, "scatterChart");
        var scatterChart = FirstChartElement(scatterCharts);
        var areaCharts = FindChartElements(plotArea, "areaChart");
        var areaChart = FirstChartElement(areaCharts);
        var threeDAreaCharts = FindChartElements(plotArea, "area3DChart");
        var threeDAreaChart = FirstChartElement(threeDAreaCharts);
        var radarCharts = FindChartElements(plotArea, "radarChart");
        var stockCharts = FindChartElements(plotArea, "stockChart");
        var deferredAdvancedChart = HasDirectSupportedChart(plotArea) ? null : FindDeferredAdvancedChart(plotArea);
        var threeDBarChart = plotArea?.Element(ChartNs + "bar3DChart");
        var bubbleChart = plotArea?.Element(ChartNs + "bubbleChart");
        var threeDPieChart = plotArea?.Element(ChartNs + "pie3DChart");
        var pieChart = plotArea?.Element(ChartNs + "pieChart");
        var doughnutChart = plotArea?.Element(ChartNs + "doughnutChart");
        var ofPieChart = plotArea?.Element(ChartNs + "ofPieChart");
        bool read;
        if (ofPieChart is not null)
            read = TryReadOfPieChart(chartXml, ofPieChart, sheetId, sheetNameResolver, out chart);
        else if (doughnutChart is not null)
            read = TryReadPieFamilyChart(chartXml, doughnutChart, sheetId, ChartType.Doughnut, sheetNameResolver, out chart);
        else if (threeDPieChart is not null)
            read = TryReadPieFamilyChart(chartXml, threeDPieChart, sheetId, ChartType.ThreeDPie, sheetNameResolver, out chart);
        else if (pieChart is not null)
            read = TryReadPieFamilyChart(chartXml, pieChart, sheetId, ChartType.Pie, sheetNameResolver, out chart);
        else if (bubbleChart is not null)
            read = TryReadBubbleChart(chartXml, bubbleChart, sheetId, sheetNameResolver, out chart);
        else if (areaChart is not null && barChart is not null)
            read = TryReadBarLineComboChart(chartXml, plotArea, barCharts, lineCharts, scatterCharts, areaCharts, sheetId, sheetNameResolver, out chart);
        else if (areaChart is not null && lineChart is not null)
            read = TryReadAreaLineComboChart(chartXml, plotArea, areaCharts, lineCharts, sheetId, sheetNameResolver, out chart);
        else if (areaCharts.Count > 0)
            // An area chart, or an area chart with XY series (ChartModel.ComboScatterSeriesIndexes).
            read = TryReadAreaChart(chartXml, plotArea, areaCharts, sheetId, ReadAreaChartType(areaChart), sheetNameResolver, out chart, scatterCharts);
        else if (threeDAreaChart is not null)
            read = TryReadAreaChart(chartXml, plotArea, threeDAreaCharts, sheetId, ChartType.ThreeDArea, sheetNameResolver, out chart);
        else if (barChart is not null && scatterCharts.Count > 0)
            // A column chart with XY series, with or without line series too.
            read = TryReadBarLineComboChart(chartXml, plotArea, barCharts, lineCharts, scatterCharts, [], sheetId, sheetNameResolver, out chart);
        else if (scatterCharts.Count > 0 && lineChart is not null && ReadLineGrouping(lineChart) == ChartLineGrouping.Standard)
            // A line chart with XY series: the XY series ride over the line chart's category axis.
            read = TryReadLineChart(chartXml, plotArea, lineCharts, sheetId, sheetNameResolver, out chart, scatterCharts);
        else if (scatterCharts.Count > 0)
            read = TryReadScatterChart(chartXml, plotArea, scatterCharts, sheetId, sheetNameResolver, out chart);
        else if (barChart is not null && lineChart is not null)
            read = TryReadBarLineComboChart(chartXml, plotArea, barCharts, lineCharts, [], [], sheetId, sheetNameResolver, out chart);
        else if (lineCharts.Count > 1)
            read = TryReadLineChart(chartXml, plotArea, lineCharts, sheetId, sheetNameResolver, out chart);
        else if (lineChart is not null)
            read = TryReadLineChart(chartXml, plotArea, [lineChart], sheetId, sheetNameResolver, out chart);
        else if (threeDLineChart is not null)
            read = TryReadLineLikeChart(chartXml, plotArea, threeDLineCharts, sheetId, ChartType.ThreeDLine, sheetNameResolver, out chart);
        else if (radarCharts.Count > 0)
            read = TryReadLineLikeChart(chartXml, plotArea, radarCharts, sheetId, ChartType.Radar, sheetNameResolver, out chart);
        else if (stockCharts.Count > 0)
            read = TryReadStockChart(chartXml, plotArea, stockCharts, barCharts, sheetId, sheetNameResolver, out chart);
        else if (threeDBarChart is not null)
            read = TryReadThreeDBarChart(chartXml, threeDBarChart, sheetId, sheetNameResolver, out chart);
        else if (deferredAdvancedChart is { } advanced)
            read = TryReadDeferredAdvancedChart(chartXml, advanced.Element, sheetId, advanced.Type, fallbackDataRange, sheetNameResolver, out chart);
        else if (barChart is not null)
            read = TryReadBarChart(chartXml, plotArea, barCharts, sheetId, sheetNameResolver, out chart);
        else
            return false;

        if (read)
        {
            // A line group's <c:grouping> (Line / Stacked Line / 100% Stacked Line) applies to
            // plain and 3-D line charts and to the line part of a combo chart alike.
            if (lineChart is not null || threeDLineChart is not null)
                chart.LineGrouping = ReadLineGrouping(lineChart ?? threeDLineChart);
            if (threeDBarChart is not null && chart.Type is ChartType.ThreeDColumn or ChartType.ThreeDBar)
                ApplyBarShapes(threeDBarChart, chart);
            if (deferredAdvancedChart is { Type: ChartType.Surface or ChartType.ThreeDSurface } surface &&
                chart.Type == surface.Type)
            {
                ApplySurfaceWireframe(surface.Element, chart);
            }
            XlsxChartMetadataReader.ApplyPackageMetadata(chartXml, chart);
            ApplyChartBehaviorMetadata(chartXml, chart);
            ApplyPivotSourceMetadata(chartXml, chart);
        }

        return read;
    }

    private static XElement? FindPlotArea(XDocument chartXml)
    {
        var standardPlotArea = chartXml.Root?
            .Element(ChartNs + "chart")?
            .Element(ChartNs + "plotArea");
        if (standardPlotArea is not null)
            return standardPlotArea;

        return FindDescendantByLocalName(chartXml.Root, "plotArea");
    }

    private static List<XElement> FindChartElements(XElement? plotArea, string localName) =>
        plotArea?.Elements(ChartNs + localName).ToList() ?? [];

    private static XElement? FirstChartElement(IReadOnlyList<XElement> elements) =>
        elements.Count == 0 ? null : elements[0];

    private static XElement? FindDescendantByLocalName(XElement? element, string localName)
    {
        if (element is null)
            return null;

        foreach (var candidate in element.Descendants())
        {
            if (candidate.Name.LocalName == localName)
                return candidate;
        }

        return null;
    }

    /// <summary>
    /// Collects verbatim series formulas when any formula in the set cannot be parsed
    /// as a single rectangular range (multi-area case). Sets
    /// <see cref="ChartModel.VerbatimSeriesFormulas"/> on the model when triggered.
    /// </summary>
    private static void ApplyVerbatimSeriesFormulasIfNeeded(
        IEnumerable<XElement> allSeries,
        SheetId sheetId,
        ChartModel chart) =>
        ApplyVerbatimSeriesFormulasIfNeeded(allSeries, sheetId, sheetNameResolver: null, chart);

    /// <summary>
    /// R106-io-chart-series-cross-sheet: overload threading the sheet-name resolver through to
    /// <see cref="XlsxChartSeriesRangeReader.TryCollectVerbatimFormulas"/> so a series whose
    /// &lt;c:val&gt;/&lt;c:cat&gt; formula resolves cleanly to a DIFFERENT sheet than the chart's
    /// own host sheet still gets captured — without the resolver, that same formula silently
    /// "parses" against the chart's own sheet and is never flagged as needing the verbatim
    /// round-trip path, so a mixed same-sheet + cross-sheet chart loses the cross-sheet series on
    /// the next save (see XlsxChartXmlWriter.Series.cs GetChartSeriesStripSequence).
    /// </summary>
    private static void ApplyVerbatimSeriesFormulasIfNeeded(
        IEnumerable<XElement> allSeries,
        SheetId sheetId,
        IReadOnlyDictionary<string, SheetId>? sheetNameResolver,
        ChartModel chart)
    {
        var seriesList = allSeries as IReadOnlyList<XElement> ?? allSeries.ToList();
        if (chart.Type is ChartType.Scatter or ChartType.Bubble && seriesList.Count > 0)
        {
            // Independent X/Y/size ranges cannot be reconstructed from their bounding rectangle.
            // Keep ordinary contiguous sources live and retain every formula for other layouts.
            var rows = chart.SeriesInRows;
            var range = chart.DataRange;
            var firstStrip = rows ? range.Start.Row : range.Start.Col;
            var firstPoint = (rows ? range.Start.Col : range.Start.Row) + (chart.FirstRowIsHeader ? 1u : 0u);
            var lastPoint = rows ? range.End.Col : range.End.Row;
            var stride = chart.Type == ChartType.Bubble ? 2u : 1u;
            bool Matches(XElement series, string container, uint strip)
            {
                var formula = XlsxChartSeriesRangeReader.ReadFirstFormula(series, container);
                if (formula is null || !XlsxChartSeriesRangeReader.TryParseFormulaRange(formula, sheetId, sheetNameResolver, out var actual))
                    return false;
                var start = rows ? new CellAddress(sheetId, strip, firstPoint) : new CellAddress(sheetId, firstPoint, strip);
                var end = rows ? new CellAddress(sheetId, strip, lastPoint) : new CellAddress(sheetId, lastPoint, strip);
                return actual.Start == start && actual.End == end;
            }
            var independent = chart.EmbeddedSeriesData is { Count: > 0 } ||
                seriesList.Select((series, index) => (series, index)).Any(item =>
                    !Matches(item.series, "xVal", firstStrip) ||
                    !Matches(item.series, "yVal", firstStrip + 1 + (uint)item.index * stride) ||
                    (stride == 2 && !Matches(item.series, "bubbleSize", firstStrip + 2 + (uint)item.index * stride)));
            if (independent)
            {
                chart.EmbeddedSeriesData = XlsxChartSeriesRangeReader.ReadSeriesCache(seriesList, xy: true, bubble: stride == 2);
                UseSnapshotForMixedSheetChart(chart, seriesList, sheetId, sheetNameResolver);
                return;
            }
        }

        if (chart.EmbeddedSeriesData is { Count: > 0 }
            && XlsxChartSeriesRangeReader.MixesSheets(seriesList, sheetId, sheetNameResolver))
        {
            UseSnapshotForMixedSheetChart(chart, seriesList, sheetId, sheetNameResolver);
            return;
        }

        // A series of typed-in values (Excel's ={1,2,3}) has no cells, so no data range holds it:
        // keep the chart by its series formulas and caches, as for a chart over several sheets,
        // or the series is lost.
        if (chart.Type is not (ChartType.Stock or ChartType.Scatter or ChartType.Bubble) &&
            seriesList.Any(series => XlsxChartSeriesRangeReader.ReadFirstFormula(series, "val") is null &&
                                     series.Elements(ChartNs + "val").Elements(ChartNs + "numLit").Any()))
        {
            var inRows = chart.SeriesInRows;
            chart.EmbeddedSeriesData = XlsxChartSeriesRangeReader.ReadSeriesCache(seriesList);
            UseSnapshotForMixedSheetChart(chart, seriesList, sheetId, sheetNameResolver);
            chart.SeriesInRows = inRows;
            return;
        }

        if (chart.Type is not (ChartType.Stock or ChartType.Scatter or ChartType.Bubble))
        {
            var horizontalValues = seriesList.Select(series => XlsxChartSeriesRangeReader.ReadFirstFormula(series, "val"))
                .Where(formula => formula is not null)
                .Select(formula => XlsxChartSeriesRangeReader.TryParseFormulaRange(formula!, sheetId, sheetNameResolver, out var range)
                    ? (GridRange?)range : null)
                .Where(range => range.HasValue).Select(range => range!.Value).ToArray();
            var hasHorizontalValues = horizontalValues.Any(range => range.Start.Row == range.End.Row && range.Start.Col != range.End.Col);
            var firstDataColumn = chart.DataRange.Start.Col + (chart.FirstRowIsHeader ? 1u : 0u);
            var firstDataRow = chart.DataRange.Start.Row + (chart.FirstColIsCategories ? 1u : 0u);
            var rowIndependent = chart.SeriesInRows && horizontalValues.Select((range, position) => (range, position)).Any(item =>
                item.range.Start.Sheet != sheetId || item.range.Start.Row != firstDataRow + (uint)item.position ||
                item.range.Start.Col != firstDataColumn || item.range.End.Col != chart.DataRange.End.Col);
            var rowCategoriesIndependent = chart.SeriesInRows && chart.FirstColIsCategories && seriesList.Any(series =>
                XlsxChartSeriesRangeReader.ReadFirstFormula(series, "cat") is { } formula &&
                XlsxChartSeriesRangeReader.TryParseFormulaRange(formula, sheetId, sheetNameResolver, out var range) &&
                (range.Start.Sheet != sheetId || range.Start.Row != chart.DataRange.Start.Row ||
                 range.End.Row != range.Start.Row || range.Start.Col != firstDataColumn || range.End.Col != chart.DataRange.End.Col));
            if (rowIndependent || rowCategoriesIndependent || (!chart.SeriesInRows && hasHorizontalValues))
            {
                var inRows = chart.SeriesInRows;
                chart.EmbeddedSeriesData = XlsxChartSeriesRangeReader.ReadSeriesCache(seriesList);
                UseSnapshotForMixedSheetChart(chart, seriesList, sheetId, sheetNameResolver);
                chart.SeriesInRows = inRows;
                return;
            }
        }

        // A single rectangular source cannot represent series with different point extents.
        // Preserve the original formulas for every series so the category range stays aligned.
        if (!chart.SeriesInRows && chart.Type is not (ChartType.Stock or ChartType.Scatter or ChartType.Bubble))
        {
            var firstDataRow = chart.DataRange.Start.Row + (chart.FirstRowIsHeader ? 1u : 0u);
            var independent = seriesList.Any(series => XlsxChartSeriesRangeReader.ReadFirstFormula(series, "val") is { } formula &&
                XlsxChartSeriesRangeReader.TryParseFormulaRange(formula, sheetId, sheetNameResolver, out var range) &&
                (range.Start.Sheet != sheetId || range.Start.Row != firstDataRow || range.End.Row != chart.DataRange.End.Row ||
                 range.Start.Col != range.End.Col)) ||
                chart.FirstColIsCategories && seriesList.Any(series =>
                    XlsxChartSeriesRangeReader.ReadFirstFormula(series, "cat") is { } formula &&
                    XlsxChartSeriesRangeReader.TryParseFormulaRange(formula, sheetId, sheetNameResolver, out var range) &&
                    (range.Start.Sheet != sheetId || range.Start.Col != chart.DataRange.Start.Col ||
                     range.Start.Row != firstDataRow || range.End.Row != chart.DataRange.End.Row || range.Start.Col != range.End.Col));
            if (independent)
            {
                var firstColumn = chart.DataRange.Start.Col + (chart.FirstColIsCategories ? 1u : 0u);
                if (chart.SeriesColumnMappings.Any(mapping => mapping.ValueColumn < firstColumn || mapping.ValueColumn > chart.DataRange.End.Col))
                {
                    chart.EmbeddedSeriesData = XlsxChartSeriesRangeReader.ReadSeriesCache(seriesList);
                    UseSnapshotForMixedSheetChart(chart, seriesList, sheetId, sheetNameResolver);
                }
                else
                    chart.VerbatimSeriesFormulas = XlsxChartSeriesRangeReader.CollectAllSeriesFormulas(seriesList, sheetId, sheetNameResolver);
                return;
            }
        }

        var verbatim = XlsxChartSeriesRangeReader.TryCollectVerbatimFormulas(seriesList, sheetId, sheetNameResolver);
        if (verbatim is not null)
            chart.VerbatimSeriesFormulas = verbatim;
    }

    /// <summary>
    /// A chart whose series come partly from its own sheet and partly from other sheets (Excel's
    /// Analysis ToolPak Regression plots on a new sheet are one) has no single data range: draw it
    /// from the file's cached values, and keep every series formula verbatim so saving writes the
    /// same references back. The data range becomes a one-row placeholder on the chart's sheet
    /// (an XY chart's writer takes one series per column after the X column, so it spans those).
    /// </summary>
    private static void UseSnapshotForMixedSheetChart(
        ChartModel chart,
        IReadOnlyList<XElement> seriesList,
        SheetId sheetId,
        IReadOnlyDictionary<string, SheetId>? sheetNameResolver)
    {
        chart.VerbatimSeriesFormulas = XlsxChartSeriesRangeReader.CollectAllSeriesFormulas(seriesList, sheetId, sheetNameResolver);
        var width = chart.Type is ChartType.Scatter or ChartType.Bubble ? (uint)seriesList.Count * (chart.Type == ChartType.Bubble ? 2u : 1u) : 0u;
        chart.DataRange = new GridRange(
            new CellAddress(sheetId, 1, 1),
            new CellAddress(sheetId, 1, Math.Min(CellAddress.MaxCol, 1 + width)));
        // A header-only placeholder has no data rows, so the chart always draws its snapshot.
        chart.FirstRowIsHeader = true;
        chart.FirstColIsCategories = false;
        chart.SeriesInRows = false;
        chart.SeriesColumnMappings = [];
    }
}
