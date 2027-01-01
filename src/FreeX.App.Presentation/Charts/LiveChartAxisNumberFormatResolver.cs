using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Projects source-linked axis formats without modifying the saved chart.</summary>
public static class LiveChartAxisNumberFormatResolver
{
    public static ChartLayoutRequest Apply(Workbook workbook, ChartLayoutRequest request)
    {
        var chart = request.Chart;
        if (chart.XAxisNumberFormatSourceLinked is null && chart.YAxisNumberFormatSourceLinked != true &&
            chart.SecondaryAxisNumberFormatSourceLinked != true)
            return request;

        GridRange? Resolve(string? formula)
        {
            if (string.IsNullOrWhiteSpace(formula) ||
                WorkbookRangeTextCodec.SplitReferences(formula).Count != 1 ||
                !ChartWorkbookReferenceResolver.TryParseReferenceRange(formula.Trim().TrimStart('='),
                    chart.DataRange.Start.Sheet, name => workbook.GetSheet(name)?.Id, workbook.NamedRanges,
                    (name, sheet) => workbook.TryGetNamedRange(name, sheet, out var named) ? named : null, out var range) ||
                (range.Start.Row != range.End.Row && range.Start.Col != range.End.Col))
                return null;
            return range;
        }

        string? Format(string? formula) => Resolve(formula) is { } range ? CellFormat(range.Start) : null;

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
                return formulas.Where(item => ChartRenderPolicyPlanner.UsesSecondaryAxis(chart, item.SeriesIndex) == secondary)
                    .OrderBy(item => item.SeriesIndex).Select(item => Format(item.ValFormula)).FirstOrDefault(value => value is not null);
            }
            var volumeStock = chart.Type == ChartType.Stock &&
                chart.StockSubtype is StockChartSubtype.VolumeHighLowClose or StockChartSubtype.VolumeOpenHighLowClose;
            var start = chart.DataRange.Start;
            var index = volumeStock
                ? secondary ? 1 : 0
                : Enumerable.Range(0, ChartTypeSupport.GetDataSeriesCount(chart))
                    .FirstOrDefault(i => ChartRenderPolicyPlanner.UsesSecondaryAxis(chart, i) == secondary, -1);
            if (index < 0)
                return null;
            var row = start.Row + (chart.SeriesInRows
                ? (chart.FirstColIsCategories ? 1u : 0u) + (uint)index
                : chart.FirstRowIsHeader ? 1u : 0u);
            var col = start.Col + (chart.SeriesInRows
                ? chart.FirstRowIsHeader ? 1u : 0u
                : (chart.FirstColIsCategories ? 1u : 0u) + (uint)index);
            return row <= chart.DataRange.End.Row && col <= chart.DataRange.End.Col
                ? CellFormat(new CellAddress(start.Sheet, row, col)) : null;
        }

        GridRange? CategoryRange()
        {
            if (chart.Type == ChartType.Stock && chart.StockDataReferences.Count > 0)
                return chart.StockDataReferences.Select(item => Resolve(item.CategoryFormula)).FirstOrDefault(range => range is not null);
            if (chart.VerbatimSeriesFormulas is { Count: > 0 } formulas)
                return formulas.OrderBy(item => item.SeriesIndex).Select(item => Resolve(item.CatFormula)).FirstOrDefault(range => range is not null);
            if (!chart.FirstColIsCategories)
                return null;
            var start = chart.DataRange.Start;
            var end = chart.DataRange.End;
            var first = new CellAddress(start.Sheet,
                start.Row + (!chart.SeriesInRows && chart.FirstRowIsHeader ? 1u : 0u),
                start.Col + (chart.SeriesInRows && chart.FirstRowIsHeader ? 1u : 0u));
            var last = new CellAddress(start.Sheet, chart.SeriesInRows ? start.Row : end.Row,
                chart.SeriesInRows ? end.Col : start.Col);
            return first.Row <= last.Row && first.Col <= last.Col ? new GridRange(first, last) : null;
        }

        string? XFormat()
        {
            if (bar)
                return ValueFormat(false);
            if (!xy)
                return CategoryRange() is { } category ? CellFormat(category.Start) : null;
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
        if (chart.XAxisNumberFormatSourceLinked == true)
            SetFormat(XFormat(), (model, code) => { model.XAxisNumberFormatCode = code; model.XAxisNumberFormat = ChartDataLabelNumberFormat.General; });
        if (chart.YAxisNumberFormatSourceLinked == true && !bar)
            SetFormat(ValueFormat(false), (model, code) => { model.YAxisNumberFormatCode = code; model.YAxisNumberFormat = ChartDataLabelNumberFormat.General; });
        if ((chart.SecondaryAxisNumberFormatSourceLinked ?? chart.YAxisNumberFormatSourceLinked) == true)
            SetFormat(ValueFormat(true), (model, code) => { model.SecondaryAxisNumberFormatCode = code; model.SecondaryAxisNumberFormat = ChartDataLabelNumberFormat.General; });
        var result = projection is null ? request : request.WithChart(projection);
        // Date axes format their generated ticks. Discrete category labels were extracted
        // before the linked format was resolved, so refresh numeric labels from their cells.
        var categoryFormat = chart.XAxisNumberFormatSourceLinked == true
            ? projection?.XAxisNumberFormatCode
            : chart.XAxisNumberFormatSourceLinked == false ? chart.XAxisNumberFormatCode : null;
        if (!bar && !xy && !chart.XAxisIsDateAxis &&
            !string.IsNullOrWhiteSpace(categoryFormat) && CategoryRange() is { } categories &&
            workbook.GetSheet(categories.Start.Sheet) is { } sheet)
        {
            var vertical = categories.Start.Col == categories.End.Col;
            var count = vertical ? categories.RowCount : categories.ColCount;
            var labels = request.Categories.ToArray();
            for (var index = 0; index < labels.Length; index++)
            {
                var source = request.SourcePointIndexes is { } indexes && index < indexes.Count ? indexes[index] : index;
                if (source < 0 || (uint)source >= count)
                    continue;
                var row = categories.Start.Row + (vertical ? (uint)source : 0);
                var col = categories.Start.Col + (vertical ? 0 : (uint)source);
                var raw = sheet.GetValue(row, col);
                if (raw is not NumberValue and not DateTimeValue)
                    continue;
                try
                {
                    var formatted = NumberFormatter.Format(raw, categoryFormat, chart.Uses1904DateSystem);
                    if (!string.IsNullOrEmpty(formatted))
                        labels[index] = formatted;
                }
                catch (ArgumentException) { }
            }
            result = result.WithCategories(labels);
        }
        return result;
    }
}
