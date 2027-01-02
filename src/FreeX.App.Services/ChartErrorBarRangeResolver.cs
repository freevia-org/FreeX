using System.Globalization;
using System.Xml.Linq;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Calc;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>Resolves custom error-bar references against the current workbook for rendering.</summary>
public static class ChartErrorBarRangeResolver
{
    public static ChartLayoutRequest Apply(Workbook workbook, ChartLayoutRequest request, SheetId? hostSheetId = null)
    {
        var chart = request.Chart;
        if (!chart.HasAnyErrorBars())
            return request;

        string? Resolve(string? formula, string? cache)
        {
            GridRange? range = null;
            if (!string.IsNullOrWhiteSpace(formula) &&
                WorkbookReferenceNavigator.TryParseReferenceRanges(formula.TrimStart('='),
                    hostSheetId ?? chart.DataRange.Start.Sheet, name => workbook.GetSheet(name)?.Id, workbook.NamedRanges,
                    (name, sheet) => workbook.TryGetNamedRange(name, sheet, out var named) ? named : null,
                out var references) && references.Count == 1)
            {
                var reference = references[0];
                if ((reference.Start.Row == reference.End.Row || reference.Start.Col == reference.End.Col) &&
                    workbook.GetSheet(reference.Start.Sheet) is not null)
                    range = reference;
            }

            if (range is null && request.SourcePointIndexes is null)
                return cache;

            var cached = range is null ? ChartRenderPolicyPlanner.ParseErrorBarRangeCache(cache, preserveIndexes: true) : null;
            if (range is null && cached is null)
                return cache;

            var reader = range is { } source
                ? ViewportService.CreateChartDataCellReader(workbook, new ChartModel { DataRange = source }, includeHiddenCells: true)
                : null;
            var count = request.Series.Select(series => series.Values.Count).DefaultIfEmpty().Max();
            var points = new XElement("numCache", new XElement("ptCount", new XAttribute("val", count)));
            for (var i = 0; i < count; i++)
            {
                var index = request.SourcePointIndexes is { } indexes && i < indexes.Count ? indexes[i] : i;
                double value = 0;
                if (range is { } live && reader is not null)
                {
                    var vertical = live.Start.Col == live.End.Col;
                    var length = vertical ? live.RowCount : live.ColCount;
                    if ((uint)index < length)
                    {
                        var (raw, text) = reader(live.Start.Row + (vertical ? (uint)index : 0),
                            live.Start.Col + (vertical ? 0 : (uint)index));
                        if (ChartRenderPolicyPlanner.TryGetNumericValue(raw, text, out var numeric))
                            value = numeric;
                    }
                }
                else if (cached is not null && (uint)index < cached.Count)
                    value = cached[index];

                points.Add(new XElement("pt", new XAttribute("idx", i),
                    new XElement("v", value.ToString("R", CultureInfo.InvariantCulture))));
            }
            return points.ToString(SaveOptions.DisableFormatting);
        }

        var projection = chart.ShallowClone();
        // Keep the workbook's raw XML intact. The rendering projection can carry both
        // directions as typed entries, including live custom-range values.
        if (chart.Type is ChartType.Scatter or ChartType.Bubble && chart.AdditionalSeriesErrorBarsXml.Count > 0)
        {
            var entries = chart.SeriesErrorBars.Count > 0
                ? chart.SeriesErrorBars.ToList()
                : request.Series.Select(series => ChartSeriesErrorBars.FromChart(chart, series.SeriesIndex)).ToList();
            foreach (var raw in chart.AdditionalSeriesErrorBarsXml)
                if (ChartErrorBarXmlReader.Read(raw.RawXml, raw.SeriesIndex) is { } entry)
                    entries.Add(entry);
            projection.SeriesErrorBars = entries;
            projection.AdditionalSeriesErrorBarsXml = [];
        }
        if (projection.SeriesErrorBars.Count > 0)
        {
            projection.SeriesErrorBars = projection.SeriesErrorBars.Select(entry => entry.Kind == ChartErrorBarKind.Custom
                ? entry with
                {
                    PlusRangeCacheXml = Resolve(entry.PlusRangeFormula, entry.PlusRangeCacheXml),
                    MinusRangeCacheXml = Resolve(entry.MinusRangeFormula, entry.MinusRangeCacheXml)
                }
                : entry).ToList();
        }
        else if (chart.ErrorBarKind == ChartErrorBarKind.Custom)
        {
            projection.ErrorBarPlusRangeCacheXml = Resolve(chart.ErrorBarPlusRangeFormula, chart.ErrorBarPlusRangeCacheXml);
            projection.ErrorBarMinusRangeCacheXml = Resolve(chart.ErrorBarMinusRangeFormula, chart.ErrorBarMinusRangeCacheXml);
        }
        else
            return request;

        return request.WithChart(projection);
    }
}
