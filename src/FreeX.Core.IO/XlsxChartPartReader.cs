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
            read = TryReadAreaChart(chartXml, plotArea, areaCharts, sheetId, ReadAreaChartType(areaChart), sheetNameResolver, out chart);
        else if (threeDAreaChart is not null)
            read = TryReadAreaChart(chartXml, plotArea, threeDAreaCharts, sheetId, ChartType.ThreeDArea, sheetNameResolver, out chart);
        else if (barChart is not null && lineChart is not null && scatterCharts.Count > 0)
            read = TryReadBarLineComboChart(chartXml, plotArea, barCharts, lineCharts, scatterCharts, [], sheetId, sheetNameResolver, out chart);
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
        if (chart.EmbeddedSeriesData is { Count: > 0 }
            && XlsxChartSeriesRangeReader.MixesSheets(seriesList, sheetId, sheetNameResolver))
        {
            UseSnapshotForMixedSheetChart(chart, seriesList, sheetId, sheetNameResolver);
            return;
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
