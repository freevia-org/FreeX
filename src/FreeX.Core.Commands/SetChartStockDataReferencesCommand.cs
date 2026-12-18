using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Updates the worksheet references for the fixed dimensions of a stock chart.</summary>
public sealed class SetChartStockDataReferencesCommand(
    SheetId sheetId, Guid chartId, IReadOnlyList<ChartStockDataReference> references) : IWorkbookCommand
{
    private List<ChartStockDataReference>? _previous;
    private bool _applied;
    private StockChartSubtype _previousSubtype;
    public string Label => "Edit Stock Chart Data";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(sheetId);
        if (!ChartCommandGuards.TryFindChart(sheet, chartId, out var chart))
            return ChartCommandGuards.ChartNotFound();
        if (ChartCommandGuards.RejectIfEditObjectsBlocked(sheet, chart) is { } blocked) return blocked;
        if (chart.IsPivotChart) return ChartCommandGuards.SelectedChartIsPivotChart();
        var subtype = ChartStockReferencePlanner.EffectiveSubtype(chart);
        if (chart.Type != ChartType.Stock ||
            !references.Select(item => item.Dimension).SequenceEqual(ChartStockReferencePlanner.Dimensions(subtype)) ||
            references.Any(item => string.IsNullOrWhiteSpace(item.ValuesFormula)))
            return new(false, "Invalid stock chart references.");
        _previous = chart.StockDataReferences;
        _previousSubtype = chart.StockSubtype;
        chart.StockSubtype = subtype;
        _applied = true;
        static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().TrimStart('=');
        chart.StockDataReferences = references.Select(item => item with
        {
            ValuesFormula = Normalize(item.ValuesFormula)!,
            NameFormula = Normalize(item.NameFormula),
            CategoryFormula = Normalize(item.CategoryFormula),
            LiteralName = _previous.FirstOrDefault(old => old.Dimension == item.Dimension) is { } nameOld &&
                nameOld.NameFormula != Normalize(item.NameFormula) ? null : item.LiteralName,
            ValuesCacheXml = _previous.FirstOrDefault(old => old.Dimension == item.Dimension) is { } old &&
                old.ValuesFormula == Normalize(item.ValuesFormula) ? old.ValuesCacheXml : null,
            CategoryCacheXml = _previous.FirstOrDefault(old => old.Dimension == item.Dimension) is { } categoryOld &&
                categoryOld.CategoryFormula == Normalize(item.CategoryFormula) ? categoryOld.CategoryCacheXml : null
        }).ToList();
        return new(true, AffectedCells: [chart.DataRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied || !ChartCommandGuards.TryFindChart(ctx.GetSheet(sheetId), chartId, out var chart)) return;
        chart.StockDataReferences = _previous ?? [];
        chart.StockSubtype = _previousSubtype;
        _applied = false;
    }
}
