using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Resolves cell-label references into a rendering-only chart projection.</summary>
public static class LiveChartRangeDataLabelResolver
{
    public static ChartLayoutRequest Apply(
        Workbook workbook, ChartLayoutRequest request, SheetId? hostSheetId = null,
        Func<int, bool>? retainSourceIndexesForSeries = null)
    {
        request = LiveChartAxisNumberFormatResolver.Apply(workbook, request);
        request = LiveChartDataLabelNumberFormatResolver.Apply(workbook, request);
        var titledChart = LiveChartTitleResolver.Apply(workbook, request.Chart, hostSheetId);
        if (!ReferenceEquals(titledChart, request.Chart))
            request = request.WithChart(titledChart);
        request = LiveChartTitleResolver.ApplyAutomatic(request);
        request = LiveChartCategoryHierarchyResolver.Apply(workbook, request, hostSheetId);
        request = LiveChartCustomDataLabelResolver.Apply(workbook, request, hostSheetId);
        var chart = request.Chart;
        if (chart.SeriesRangeDataLabels.Count == 0)
            return request;

        List<ChartRangeDataLabel>? labels = null;
        foreach (var definition in chart.SeriesRangeDataLabels)
        {
            var formula = definition.Formula?.Trim().TrimStart('=');
            if (string.IsNullOrWhiteSpace(formula) || WorkbookRangeTextCodec.SplitReferences(formula).Count != 1 ||
                !ChartWorkbookReferenceResolver.TryParseReferenceRange(formula, hostSheetId ?? chart.DataRange.Start.Sheet,
                    name => workbook.GetSheet(name)?.Id, workbook.NamedRanges,
                    (name, sheet) => workbook.TryGetNamedRange(name, sheet, out var named) ? named : null,
                    out var range) ||
                (range.Start.Row != range.End.Row && range.Start.Col != range.End.Col) ||
                workbook.GetSheet(range.Start.Sheet) is null)
                continue;

            var series = request.Series.FirstOrDefault(item => item.SeriesIndex == definition.SeriesIndex);
            if (series is null)
                continue;

            labels ??= [.. chart.RangeDataLabels];
            labels.RemoveAll(label => label.SeriesIndex == definition.SeriesIndex);
            var read = ViewportService.CreateChartDataCellReader(workbook,
                new ChartModel { DataRange = range }, includeHiddenCells: true);
            var vertical = range.Start.Col == range.End.Col;
            var length = vertical ? range.RowCount : range.ColCount;
            for (var point = 0; point < series.Values.Count; point++)
            {
                var source = request.SourcePointIndexes is { } indexes && point < indexes.Count ? indexes[point] : point;
                if (source < 0 || (uint)source >= length)
                    continue;
                var (_, text) = read(range.Start.Row + (vertical ? (uint)source : 0),
                    range.Start.Col + (vertical ? 0 : (uint)source));
                var labelIndex = retainSourceIndexesForSeries?.Invoke(definition.SeriesIndex) == true ? source : point;
                labels.Add(new ChartRangeDataLabel(definition.SeriesIndex, labelIndex, text));
            }
        }

        if (labels is null)
            return request;
        var projection = chart.ShallowClone();
        projection.RangeDataLabels = labels;
        return request.WithChart(projection);
    }
}
