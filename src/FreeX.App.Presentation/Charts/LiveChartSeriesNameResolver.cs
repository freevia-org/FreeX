using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Resolves imported chart title references against the current workbook.</summary>
public static class LiveChartSeriesNameResolver
{
    public static Func<int, string?>? Create(Workbook workbook, ChartModel chart)
    {
        if (chart.SeriesNameOverrides.Count == 0 && string.IsNullOrWhiteSpace(chart.StockVolumeNameFormula))
            return null;

        var names = new Dictionary<int, string?>();
        void Resolve(int index, string formulaText)
        {
            var formula = formulaText.Trim().TrimStart('=');
            if (!ChartWorkbookReferenceResolver.TryParseReferenceRange(
                    formula, chart.DataRange.Start.Sheet, name => workbook.GetSheet(name)?.Id,
                    workbook.NamedRanges,
                    (name, sheet) => workbook.TryGetNamedRange(name, sheet, out var range) ? range : null,
                    out var reference) || reference.Start != reference.End)
                return;

            var reader = ViewportService.CreateChartDataCellReader(workbook,
                new ChartModel { DataRange = reference }, includeHiddenCells: true);
            var (_, display) = reader(reference.Start.Row, reference.Start.Col);
            if (!string.IsNullOrWhiteSpace(display))
                names[index] = display;
        }
        foreach (var entry in chart.SeriesNameOverrides)
            Resolve(entry.SeriesIndex, entry.Formula);
        // Volume is a separate bar plot and can share an XML index with a price series.
        if (chart.StockVolumeNameFormula is { Length: > 0 } volumeFormula)
            Resolve(-1, volumeFormula);

        return index => names.GetValueOrDefault(index);
    }
}
