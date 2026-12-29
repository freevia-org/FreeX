using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Resolves linked label formats per source cell for rendering.</summary>
public static class LiveChartDataLabelNumberFormatResolver
{
    public static ChartLayoutRequest Apply(Workbook workbook, ChartLayoutRequest request)
    {
        var chart = request.Chart;
        if (chart.DataLabelNumberFormatSourceLinked != true &&
            !chart.SeriesDataLabelFormats.Any(item => item.NumberFormatSourceLinked == true) &&
            !chart.PointDataLabelFormats.Any(item => item.NumberFormatSourceLinked == true))
            return request;

        var ranges = new Dictionary<int, GridRange?>();
        GridRange? SourceRange(int seriesIndex)
        {
            if (ranges.TryGetValue(seriesIndex, out var cached))
                return cached;
            string? formula = chart.Type == ChartType.Stock && chart.StockDataReferences.Count > 0
                ? chart.StockDataReferences.FirstOrDefault(item => item.Dimension == StockChartDimension.Close)?.ValuesFormula
                : chart.VerbatimSeriesFormulas?.LastOrDefault(item => item.SeriesIndex == seriesIndex)?.ValFormula;
            if (!string.IsNullOrWhiteSpace(formula))
            {
                if (!ChartWorkbookReferenceResolver.TryParseReferenceRange(formula.Trim().TrimStart('='),
                    chart.DataRange.Start.Sheet, name => workbook.GetSheet(name)?.Id, workbook.NamedRanges,
                    (name, sheet) => workbook.TryGetNamedRange(name, sheet, out var named) ? named : null, out var range) ||
                    (range.Start.Row != range.End.Row && range.Start.Col != range.End.Col))
                    return ranges[seriesIndex] = null;
                return ranges[seriesIndex] = range;
            }
            return ranges[seriesIndex] = null;
        }

        CellAddress? Source(int seriesIndex, int point)
        {
            if (point < 0)
                return null;
            if (SourceRange(seriesIndex) is { } range)
            {
                var vertical = range.Start.Col == range.End.Col;
                var length = vertical ? range.RowCount : range.ColCount;
                return (uint)point < length
                    ? new CellAddress(range.Start.Sheet, range.Start.Row + (vertical ? (uint)point : 0),
                        range.Start.Col + (vertical ? 0 : (uint)point)) : null;
            }

            if (chart.VerbatimSeriesFormulas is { Count: > 0 } || chart.StockDataReferences.Count > 0)
                return null;
            var start = chart.DataRange.Start;
            var seriesOffset = seriesIndex;
            if (chart.Type is ChartType.Scatter or ChartType.Bubble)
                seriesOffset = 1 + seriesIndex * (chart.Type == ChartType.Bubble ? 2 : 1);
            else if (chart.Type == ChartType.Stock)
                seriesOffset = (chart.StockSubtype is StockChartSubtype.VolumeHighLowClose or StockChartSubtype.VolumeOpenHighLowClose ? 1 : 0) +
                    (chart.StockSubtype is StockChartSubtype.OpenHighLowClose or StockChartSubtype.VolumeOpenHighLowClose ? 1 : 0) + 2;
            var row = start.Row + (chart.SeriesInRows
                ? (chart.FirstColIsCategories ? 1u : 0u) + (uint)seriesOffset
                : (chart.FirstRowIsHeader ? 1u : 0u) + (uint)point);
            var categoryOffset = chart.Type is ChartType.Scatter or ChartType.Bubble ? 0u : chart.FirstColIsCategories ? 1u : 0u;
            var col = start.Col + (chart.SeriesInRows
                ? (chart.FirstRowIsHeader ? 1u : 0u) + (uint)point
                : categoryOffset + (uint)seriesOffset);
            return row <= chart.DataRange.End.Row && col <= chart.DataRange.End.Col
                ? new CellAddress(start.Sheet, row, col) : null;
        }

        var seriesFormats = chart.SeriesDataLabelFormats.GroupBy(item => item.SeriesIndex)
            .ToDictionary(group => group.Key, group => group.Last());
        var points = chart.PointDataLabelFormats.GroupBy(item => (item.SeriesIndex, item.PointIndex))
            .ToDictionary(group => group.Key, group => group.Last());
        var formats = new Dictionary<(int Series, int Point), string>();
        foreach (var series in request.Series)
        {
            var seriesFormat = seriesFormats.GetValueOrDefault(series.SeriesIndex);
            for (var index = 0; index < series.Values.Count; index++)
            {
                var key = (series.SeriesIndex, index);
                var existing = points.GetValueOrDefault(key);
                // A format code without a link flag is an explicit override at that level.
                var linked = existing?.NumberFormatSourceLinked ??
                    (existing?.NumberFormatCode is not null ? false : seriesFormat?.NumberFormatSourceLinked ??
                        (seriesFormat?.NumberFormatCode is not null ? false : chart.DataLabelNumberFormatSourceLinked));
                if (linked != true)
                    continue;
                var sourceIndex = request.SourcePointIndexes is { } indexes && index < indexes.Count ? indexes[index] : index;
                if (Source(series.SeriesIndex, sourceIndex) is not { } address ||
                    workbook.GetSheet(address.Sheet) is not { } sheet)
                    continue;
                var code = workbook.GetStyle(sheet.GetEffectiveStyleId(address.Row, address.Col)).NumberFormat;
                if (string.IsNullOrWhiteSpace(code))
                    continue;
                formats[key] = code;
            }
        }
        return formats.Count == 0 ? request : request.WithSourceDataLabelNumberFormats(formats);
    }

    public static ChartPointDataLabelFormat? ResolvePointFormat(
        ChartLayoutRequest request, int series, int point, ChartPointDataLabelFormat? existing)
    {
        if (request.SourceDataLabelNumberFormats?.TryGetValue((series, point), out var code) != true)
            return existing;
        return (existing ?? new ChartPointDataLabelFormat(series, point)) with { NumberFormatCode = code };
    }
}
