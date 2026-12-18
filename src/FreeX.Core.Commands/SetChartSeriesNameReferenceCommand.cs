using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Changes the worksheet reference used as a chart series title.</summary>
public sealed class SetChartSeriesNameReferenceCommand(
    SheetId sheetId, Guid chartId, int seriesIndex, string formula) : IWorkbookCommand
{
    private List<ChartSeriesNameOverride>? _previousNames;
    private List<ChartSeriesVerbatimFormulas>? _previousFormulas;
    private bool _applied;

    public string Label => "Set Chart Series Name";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(sheetId);
        if (!ChartCommandGuards.TryFindChart(sheet, chartId, out var chart))
            return ChartCommandGuards.ChartNotFound();
        if (ChartCommandGuards.RejectIfEditObjectsBlocked(sheet, chart) is { } blocked)
            return blocked;
        if (chart.IsPivotChart)
            return ChartCommandGuards.SelectedChartIsPivotChart();
        if (chart.Type is ChartType.Stock or ChartType.Scatter or ChartType.Bubble)
            return new CommandOutcome(false, "This chart does not support editing individual series names.");
        var start = chart.DataRange.Start.Col + (chart.FirstColIsCategories ? 1u : 0u);
        var columns = ChartSeriesColumnPolicy.GetCurrentSeriesColumns(chart, start, chart.DataRange.End.Col);
        var snapshot = chart.EmbeddedSeriesData is { Count: > 0 } && chart.SeriesColumnMappings.Count == 0 &&
            chart.DataRange.RowCount <= (chart.FirstRowIsHeader ? 1u : 0u);
        var rowSeriesCount = (long)chart.DataRange.RowCount - (chart.FirstColIsCategories ? 1 : 0);
        var exists = snapshot ? chart.EmbeddedSeriesData!.Any(item => item.SeriesIndex == seriesIndex)
            : chart.SeriesInRows ? seriesIndex >= 0 && seriesIndex < rowSeriesCount
            : columns.Any(column => column.SeriesIndex == seriesIndex);
        if (!exists || string.IsNullOrWhiteSpace(formula))
            return new CommandOutcome(false, "Invalid series or name reference.");

        var normalized = formula.Trim().TrimStart('=');
        if (chart.SeriesNameOverrides.LastOrDefault(name => name.SeriesIndex == seriesIndex)?.Formula == normalized &&
            chart.VerbatimSeriesFormulas?.Any(entry => entry.SeriesIndex == seriesIndex && entry.TxFormula is not null && entry.TxFormula != normalized) != true)
            return new CommandOutcome(true, IsNoOp: true);

        _previousNames = chart.SeriesNameOverrides;
        _previousFormulas = chart.VerbatimSeriesFormulas;
        _applied = true;
        chart.SeriesNameOverrides = chart.SeriesNameOverrides
            .Where(name => name.SeriesIndex != seriesIndex)
            .Append(new ChartSeriesNameOverride(seriesIndex, normalized)).ToList();
        if (chart.VerbatimSeriesFormulas is { } formulas)
            chart.VerbatimSeriesFormulas = formulas.Select(entry => entry.SeriesIndex == seriesIndex
                ? entry with { TxFormula = normalized } : entry).ToList();
        return new CommandOutcome(true, AffectedCells: [chart.DataRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied || !ChartCommandGuards.TryFindChart(ctx.GetSheet(sheetId), chartId, out var chart))
            return;
        chart.SeriesNameOverrides = _previousNames ?? [];
        chart.VerbatimSeriesFormulas = _previousFormulas;
        _applied = false;
    }
}
