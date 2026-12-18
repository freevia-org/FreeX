using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Assigns a shared category-label reference without changing the value-series ranges.</summary>
public sealed class SetChartCategoryReferenceCommand(
    SheetId sheetId, Guid chartId, string formula) : IWorkbookCommand
{
    private List<ChartSeriesVerbatimFormulas>? _formulas;
    private List<ChartSeriesColumnMapping>? _mappings;
    private bool _applied;

    public string Label => "Set Chart Category Labels";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(sheetId);
        if (!ChartCommandGuards.TryFindChart(sheet, chartId, out var chart))
            return ChartCommandGuards.ChartNotFound();
        if (ChartCommandGuards.RejectIfEditObjectsBlocked(sheet, chart) is { } blocked)
            return blocked;
        if (chart.IsPivotChart)
            return ChartCommandGuards.SelectedChartIsPivotChart();
        if (chart.Type is ChartType.Stock or ChartType.Scatter or ChartType.Bubble ||
            string.IsNullOrWhiteSpace(formula))
            return new CommandOutcome(false, "This chart does not support editing category labels.");

        var first = chart.DataRange.Start.Col + (chart.FirstColIsCategories ? 1u : 0u);
        var columns = ChartSeriesColumnPolicy.GetCurrentSeriesColumns(chart, first, chart.DataRange.End.Col);
        var snapshot = chart.EmbeddedSeriesData is { Count: > 0 } && chart.SeriesColumnMappings.Count == 0 &&
            chart.DataRange.RowCount <= (chart.FirstRowIsHeader ? 1u : 0u);
        var normalized = formula.Trim().TrimStart('=');
        var formulas = (chart.VerbatimSeriesFormulas ?? []).ToList();
        var indexes = snapshot ? chart.EmbeddedSeriesData!.Select(item => item.SeriesIndex).ToArray()
            : chart.SeriesInRows ? Enumerable.Range(0, checked((int)chart.DataRange.RowCount) - (chart.FirstColIsCategories ? 1 : 0)).ToArray()
            : columns.Select(column => column.SeriesIndex).ToArray();
        if (indexes.Length == 0)
            return new CommandOutcome(false, "The chart has no series.");
        if (indexes.All(index => formulas.LastOrDefault(entry => entry.SeriesIndex == index)?.CatFormula == normalized))
            return new CommandOutcome(true, IsNoOp: true);

        _formulas = chart.VerbatimSeriesFormulas;
        _mappings = chart.SeriesColumnMappings;
        _applied = true;
        foreach (var index in indexes)
        {
            var position = formulas.FindLastIndex(entry => entry.SeriesIndex == index);
            if (position < 0)
                formulas.Add(new(index, null, normalized, null));
            else
                formulas[position] = formulas[position] with { CatFormula = normalized, CatCacheXml = null };
        }
        chart.VerbatimSeriesFormulas = formulas;
        if (!snapshot && !chart.SeriesInRows)
            chart.SeriesColumnMappings = columns.Select(column => new ChartSeriesColumnMapping(column.SeriesIndex, column.Column)).ToList();
        return new CommandOutcome(true, AffectedCells: [chart.DataRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied || !ChartCommandGuards.TryFindChart(ctx.GetSheet(sheetId), chartId, out var chart))
            return;
        chart.VerbatimSeriesFormulas = _formulas;
        chart.SeriesColumnMappings = _mappings ?? [];
        _applied = false;
    }
}
