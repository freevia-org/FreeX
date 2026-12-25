using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Projects a linked title from the current workbook without changing the saved chart.</summary>
public static class LiveChartTitleResolver
{
    public static ChartModel Apply(Workbook workbook, ChartModel chart, SheetId? hostSheetId = null)
    {
        var formula = chart.TitleFormula?.Trim().TrimStart('=');
        if (string.IsNullOrWhiteSpace(formula) ||
            !ChartWorkbookReferenceResolver.TryParseReferenceRange(formula, hostSheetId ?? chart.DataRange.Start.Sheet,
                name => workbook.GetSheet(name)?.Id, workbook.NamedRanges,
                (name, sheet) => workbook.TryGetNamedRange(name, sheet, out var range) ? range : null,
                out var reference) || reference.Start != reference.End || workbook.GetSheet(reference.Start.Sheet) is null)
            return chart;

        var read = ViewportService.CreateChartDataCellReader(workbook,
            new ChartModel { DataRange = reference }, includeHiddenCells: true);
        var (_, text) = read(reference.Start.Row, reference.Start.Col);
        if (text == chart.Title)
            return chart;
        var projection = chart.ShallowClone();
        projection.Title = text;
        return projection;
    }
}
