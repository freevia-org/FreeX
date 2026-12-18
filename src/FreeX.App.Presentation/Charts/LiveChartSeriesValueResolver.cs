using FreeX.App.Presentation.Charts;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Reads independently referenced series and categories from the current workbook.</summary>
public static class LiveChartSeriesValueResolver
{
    public static IReadOnlyDictionary<int, ChartSeriesValueData>? Create(Workbook workbook, ChartModel chart)
    {
        var stock = chart.Type == ChartType.Stock && chart.StockDataReferences.Count > 0;
        if (!stock && (chart.Type == ChartType.Stock || chart.VerbatimSeriesFormulas is not { Count: > 0 }))
            return null;

        GridRange? Resolve(string? formula)
        {
            if (string.IsNullOrWhiteSpace(formula) || WorkbookRangeTextCodec.SplitReferences(formula).Count != 1 ||
                !ChartWorkbookReferenceResolver.TryParseReferenceRange(formula.TrimStart('='),
                    chart.DataRange.Start.Sheet, name => workbook.GetSheet(name)?.Id, workbook.NamedRanges,
                    (name, sheet) => workbook.TryGetNamedRange(name, sheet, out var range) ? range : null,
                    out var reference) ||
                (reference.Start.Row != reference.End.Row && reference.Start.Col != reference.End.Col) ||
                workbook.GetSheet(reference.Start.Sheet) is null)
                return null;
            return reference;
        }

        (IReadOnlyList<double?> Values, IReadOnlyList<string> Display) Read(GridRange reference)
        {
            var column = reference.Start.Col == reference.End.Col;
            var count = checked((int)(column ? reference.RowCount : reference.ColCount));
            var reader = ViewportService.CreateChartDataCellReader(workbook,
                new ChartModel { DataRange = reference }, includeHiddenCells: true);
            var values = new double?[count];
            var display = new string[count];
            for (var i = 0; i < count; i++)
            {
                var (raw, text) = reader(reference.Start.Row + (column ? (uint)i : 0),
                    reference.Start.Col + (column ? 0 : (uint)i));
                display[i] = text;
                values[i] = ChartRenderPolicyPlanner.TryGetNumericValue(raw, text, out var value) ? value : null;
            }
            return (values, display);
        }

        IReadOnlyList<double?>? ReadDates(GridRange? reference)
        {
            if (reference is not { } range || !(chart.XAxisIsDateAxis || stock))
                return null;
            var column = range.Start.Col == range.End.Col;
            var count = checked((int)(column ? range.RowCount : range.ColCount));
            var reader = ViewportService.CreateChartDataCellReader(workbook,
                new ChartModel { DataRange = range }, includeHiddenCells: true);
            var dates = new double?[count];
            for (var i = 0; i < count; i++)
            {
                var (raw, text) = reader(range.Start.Row + (column ? (uint)i : 0),
                    range.Start.Col + (column ? 0 : (uint)i));
                dates[i] = ChartRenderPolicyPlanner.ResolveCategoryDatePosition(chart, raw, text);
            }
            return dates;
        }

        var result = new Dictionary<int, ChartSeriesValueData>();
        if (stock)
        {
            foreach (var entry in chart.StockDataReferences)
            {
                var cached = entry.Dimension == StockChartDimension.Volume
                    ? chart.EmbeddedSeriesData?.FirstOrDefault()
                    : chart.EmbeddedSeriesData?.FirstOrDefault(item => item.SeriesIndex == entry.SeriesIndex);
                var values = Resolve(entry.ValuesFormula) is { } vr ? Read(vr)
                    : (entry.Dimension == StockChartDimension.Volume ? cached?.StockVolumeValues : cached?.Values, (IReadOnlyList<string>?)null);
                var categories = Resolve(entry.CategoryFormula) is { } cr ? Read(cr).Display : cached?.Categories;
                var name = Resolve(entry.NameFormula) is { } nr && nr.Start == nr.End ? Read(nr).Display[0]
                    : entry.LiteralName ?? (entry.Dimension == StockChartDimension.Volume ? cached?.StockVolumeName : cached?.SeriesName);
                IReadOnlyList<int>? visible = null;
                var sourceVisible = true;
                if (!chart.ShowDataInHiddenRowsAndColumns && Resolve(entry.ValuesFormula) is { } source &&
                    workbook.GetSheet(source.Start.Sheet) is { } sourceSheet)
                {
                    var vertical = source.Start.Col == source.End.Col;
                    sourceVisible = vertical ? !sourceSheet.IsColEffectivelyHidden(source.Start.Col)
                        : !sourceSheet.IsRowEffectivelyHidden(source.Start.Row);
                    var count = checked((int)(vertical ? source.RowCount : source.ColCount));
                    visible = Enumerable.Range(0, count).Where(i => vertical
                        ? !sourceSheet.IsRowEffectivelyHidden(source.Start.Row + (uint)i)
                        : !sourceSheet.IsColEffectivelyHidden(source.Start.Col + (uint)i)).ToArray();
                }
                result[(int)entry.Dimension] = new(values.Item1, values.Item2, categories, Name: name,
                    VisiblePointIndexes: visible, SourceVisible: sourceVisible,
                    CategoryDatePositions: ReadDates(Resolve(entry.CategoryFormula)));
            }
            return result;
        }
        foreach (var entry in chart.VerbatimSeriesFormulas!)
        {
            var valueRange = Resolve(entry.ValFormula);
            var categoryRange = Resolve(entry.CatFormula);
            if (valueRange is null && categoryRange is null && string.IsNullOrWhiteSpace(entry.BubbleSizeFormula))
                continue;
            var values = valueRange is { } vr ? Read(vr) : (null, null);
            var xy = chart.Type is ChartType.Scatter or ChartType.Bubble;
            var categories = !xy && categoryRange is { } cr ? Read(cr).Display : null;
            var x = xy && categoryRange is { } xr ? Read(xr).Values : null;
            var sizeRange = chart.Type == ChartType.Bubble ? Resolve(entry.BubbleSizeFormula) : null;
            var sizes = sizeRange is { } sr ? Read(sr).Values : null;
            var name = Resolve(entry.TxFormula) is { } nameRange && nameRange.Start == nameRange.End
                ? Read(nameRange).Display[0] : null;
            IReadOnlyList<int>? visible = null;
            var sourceVisible = true;
            if (!chart.ShowDataInHiddenRowsAndColumns && valueRange is { } source &&
                workbook.GetSheet(source.Start.Sheet) is { } sourceSheet)
            {
                var vertical = source.Start.Col == source.End.Col;
                sourceVisible = vertical ? !sourceSheet.IsColEffectivelyHidden(source.Start.Col)
                    : !sourceSheet.IsRowEffectivelyHidden(source.Start.Row);
                var count = checked((int)(vertical ? source.RowCount : source.ColCount));
                visible = Enumerable.Range(0, count).Where(i => vertical
                    ? !sourceSheet.IsRowEffectivelyHidden(source.Start.Row + (uint)i)
                    : !sourceSheet.IsColEffectivelyHidden(source.Start.Col + (uint)i)).ToArray();
            }
            result[entry.SeriesIndex] = new(values.Item1, values.Item2, categories, x, sizes, name,
                visible, sourceVisible, !xy ? ReadDates(categoryRange) : null);
        }
        return result.Count == 0 ? null : result;
    }
}
