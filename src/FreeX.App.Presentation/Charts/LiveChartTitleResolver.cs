using FreeX.Core.Calc;
using FreeX.Core.Model;
using System.Xml;
using System.Xml.Linq;

namespace FreeX.App.Presentation.Charts;

/// <summary>Projects a linked title from the current workbook without changing the saved chart.</summary>
public static class LiveChartTitleResolver
{
    /// <summary>Resolve Excel's retained automatic title for display without changing the saved chart.</summary>
    public static ChartLayoutRequest ApplyAutomatic(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        if (!chart.AutoTitleKept || chart.AutoTitleDeleted || chart.Title is not null ||
            !string.IsNullOrWhiteSpace(chart.TitleFormula) || !string.IsNullOrWhiteSpace(chart.TitleVerbatimXml))
            return request;

        var count = chart.EmbeddedSeriesData is { Count: > 0 } embedded
            ? embedded.Count : ChartTypeSupport.GetDataSeriesCount(chart);
        var hasName = chart.FirstRowIsHeader || chart.SeriesNameOverrides.Count > 0 ||
            chart.EmbeddedSeriesData?.Any(series => !string.IsNullOrWhiteSpace(series.SeriesName)) == true;
        var name = count == 1 && hasName ? request.Series.FirstOrDefault()?.Name : null;
        var projection = chart.ShallowClone();
        projection.Title = string.IsNullOrWhiteSpace(name) ? "Chart Title" : name;
        return request.WithChart(projection);
    }

    public static ChartModel Apply(Workbook workbook, ChartModel chart, SheetId? hostSheetId = null)
    {
        ChartModel? projection = null;
        void Resolve(string? formula, string? current, Action<ChartModel, string> set)
        {
            if (TryResolve(workbook, chart, hostSheetId, formula, out var text) && text != current)
            {
                projection ??= chart.ShallowClone();
                set(projection, text);
            }
        }

        Resolve(chart.TitleFormula, chart.Title, (target, text) => target.Title = text);
        Resolve(ReadAxisFormula(chart.XAxisTitleVerbatimXml), chart.XAxisTitle, (target, text) => target.XAxisTitle = text);
        Resolve(ReadAxisFormula(chart.YAxisTitleVerbatimXml), chart.YAxisTitle, (target, text) => target.YAxisTitle = text);
        Resolve(ReadAxisFormula(chart.SecondaryAxisTitleVerbatimXml), chart.SecondaryAxisTitle,
            (target, text) => target.SecondaryAxisTitle = text);
        return projection ?? chart;
    }

    private static string? ReadAxisFormula(string? xml)
    {
        if (string.IsNullOrEmpty(xml) || !xml.Contains("strRef", StringComparison.Ordinal))
            return null;
        try
        {
            XNamespace chartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";
            return XElement.Parse(xml).Element(chartNs + "tx")?.Element(chartNs + "strRef")?.Element(chartNs + "f")?.Value;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static bool TryResolve(Workbook workbook, ChartModel chart, SheetId? hostSheetId, string? source, out string text)
    {
        text = "";
        var formula = source?.Trim().TrimStart('=');
        if (string.IsNullOrWhiteSpace(formula) ||
            !ChartWorkbookReferenceResolver.TryParseReferenceRange(formula, hostSheetId ?? chart.DataRange.Start.Sheet,
                name => workbook.GetSheet(name)?.Id, workbook.NamedRanges,
                (name, sheet) => workbook.TryGetNamedRange(name, sheet, out var range) ? range : null,
                out var reference) || reference.Start != reference.End || workbook.GetSheet(reference.Start.Sheet) is null)
            return false;

        var read = ViewportService.CreateChartDataCellReader(workbook,
            new ChartModel { DataRange = reference }, includeHiddenCells: true);
        (_, text) = read(reference.Start.Row, reference.Start.Col);
        return true;
    }
}
