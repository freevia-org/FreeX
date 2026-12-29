using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Projects source-linked axis formats without modifying the saved chart.</summary>
public static class LiveChartAxisNumberFormatResolver
{
    public static ChartLayoutRequest Apply(Workbook workbook, ChartLayoutRequest request)
    {
        var chart = request.Chart;
        if (chart.XAxisNumberFormatSourceLinked != true && chart.YAxisNumberFormatSourceLinked != true &&
            chart.SecondaryAxisNumberFormatSourceLinked != true)
            return request;

        string? Format(string? formula)
        {
            if (string.IsNullOrWhiteSpace(formula) ||
                !ChartWorkbookReferenceResolver.TryParseReferenceRange(formula.Trim().TrimStart('='),
                    chart.DataRange.Start.Sheet, name => workbook.GetSheet(name)?.Id, workbook.NamedRanges,
                    (name, sheet) => workbook.TryGetNamedRange(name, sheet, out var named) ? named : null, out var range))
                return null;
            return CellFormat(range.Start);
        }

        string? CellFormat(CellAddress address) => workbook.GetSheet(address.Sheet) is { } sheet
            ? workbook.GetStyle(sheet.GetEffectiveStyleId(address.Row, address.Col)).NumberFormat
            : null;

        var bar = chart.Type is ChartType.Bar or ChartType.StackedBar or ChartType.PercentStackedBar or ChartType.ThreeDBar;
        var xy = chart.Type is ChartType.Scatter or ChartType.Bubble;
        string? ValueFormat(bool secondary)
        {
            if (chart.Type == ChartType.Stock && chart.StockDataReferences.Count > 0)
            {
                var dimension = secondary
                    ? chart.StockDataReferences.FirstOrDefault(item => item.Dimension == StockChartDimension.Close)
                    : chart.StockDataReferences.FirstOrDefault(item => item.Dimension == StockChartDimension.Volume)
                        ?? chart.StockDataReferences.FirstOrDefault(item => item.Dimension == StockChartDimension.Close);
                return Format(dimension?.ValuesFormula);
            }
            if (chart.VerbatimSeriesFormulas is { Count: > 0 } formulas)
            {
                var indexes = chart.SecondaryAxisSeriesIndexes.ToHashSet();
                return formulas.Where(item => indexes.Contains(item.SeriesIndex) == secondary)
                    .OrderBy(item => item.SeriesIndex).Select(item => Format(item.ValFormula)).FirstOrDefault(value => value is not null);
            }
            var volumeStock = chart.Type == ChartType.Stock &&
                chart.StockSubtype is StockChartSubtype.VolumeHighLowClose or StockChartSubtype.VolumeOpenHighLowClose;
            if (secondary && chart.SecondaryAxisSeriesIndexes.Count == 0 && !volumeStock)
                return null;
            var start = chart.DataRange.Start;
            var index = secondary ? volumeStock ? 1 : chart.SecondaryAxisSeriesIndexes.Min() : 0;
            var row = start.Row + (chart.SeriesInRows
                ? (chart.FirstColIsCategories ? 1u : 0u) + (uint)index
                : chart.FirstRowIsHeader ? 1u : 0u);
            var col = start.Col + (chart.SeriesInRows
                ? chart.FirstRowIsHeader ? 1u : 0u
                : (chart.FirstColIsCategories ? 1u : 0u) + (uint)index);
            return row <= chart.DataRange.End.Row && col <= chart.DataRange.End.Col
                ? CellFormat(new CellAddress(start.Sheet, row, col)) : null;
        }

        string? XFormat()
        {
            if (bar)
                return ValueFormat(false);
            if (!xy && !chart.XAxisIsDateAxis && chart.Type != ChartType.Stock)
                return null;
            if (chart.Type == ChartType.Stock && chart.StockDataReferences.Count > 0)
                return chart.StockDataReferences.Select(item => Format(item.CategoryFormula))
                    .FirstOrDefault(code => code is not null);
            if (chart.VerbatimSeriesFormulas is { Count: > 0 } formulas)
                return formulas.OrderBy(item => item.SeriesIndex).Select(item => Format(item.CatFormula))
                    .FirstOrDefault(code => code is not null);
            if (!xy && !chart.FirstColIsCategories)
                return null;
            var start = chart.DataRange.Start;
            var row = start.Row + (chart.SeriesInRows ? 0u : chart.FirstRowIsHeader ? 1u : 0u);
            var col = start.Col + (chart.SeriesInRows && chart.FirstRowIsHeader ? 1u : 0u);
            return row <= chart.DataRange.End.Row && col <= chart.DataRange.End.Col
                ? CellFormat(new CellAddress(start.Sheet, row, col)) : null;
        }

        ChartModel? projection = null;
        void SetFormat(string? code, Action<ChartModel, string> set)
        {
            if (string.IsNullOrWhiteSpace(code))
                return;
            projection ??= chart.ShallowClone();
            set(projection, code);
        }
        if (chart.XAxisNumberFormatSourceLinked == true && (bar || xy || chart.XAxisIsDateAxis || chart.Type == ChartType.Stock))
            SetFormat(XFormat(), (model, code) => { model.XAxisNumberFormatCode = code; model.XAxisNumberFormat = ChartDataLabelNumberFormat.General; });
        if (chart.YAxisNumberFormatSourceLinked == true && !bar)
            SetFormat(ValueFormat(false), (model, code) => { model.YAxisNumberFormatCode = code; model.YAxisNumberFormat = ChartDataLabelNumberFormat.General; });
        if ((chart.SecondaryAxisNumberFormatSourceLinked ?? chart.YAxisNumberFormatSourceLinked) == true)
            SetFormat(ValueFormat(true), (model, code) => { model.SecondaryAxisNumberFormatCode = code; model.SecondaryAxisNumberFormat = ChartDataLabelNumberFormat.General; });
        return projection is null ? request : request.WithChart(projection);
    }
}
