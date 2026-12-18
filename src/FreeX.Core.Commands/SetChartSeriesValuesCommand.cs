using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Assigns an independent worksheet range to a chart series.</summary>
public sealed class SetChartSeriesValuesCommand(
    SheetId sheetId, Guid chartId, int seriesIndex, string formula) : IWorkbookCommand
{
    private List<ChartSeriesColumnMapping>? _previousMappings;
    private List<ChartSeriesVerbatimFormulas>? _previousFormulas;
    private bool _applied;

    public string Label => "Set Chart Series Values";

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
            return new CommandOutcome(false, "This chart does not support editing individual value ranges.");

        var first = chart.DataRange.Start.Col + (chart.FirstColIsCategories ? 1u : 0u);
        var columns = ChartSeriesColumnPolicy.GetCurrentSeriesColumns(chart, first, chart.DataRange.End.Col);
        var snapshot = chart.EmbeddedSeriesData is { Count: > 0 } && chart.SeriesColumnMappings.Count == 0 &&
            chart.DataRange.RowCount <= (chart.FirstRowIsHeader ? 1u : 0u);
        var rowSeriesCount = (long)chart.DataRange.RowCount - (chart.FirstColIsCategories ? 1 : 0);
        var exists = snapshot ? chart.EmbeddedSeriesData!.Any(item => item.SeriesIndex == seriesIndex)
            : chart.SeriesInRows ? seriesIndex >= 0 && seriesIndex < rowSeriesCount
            : columns.Any(column => column.SeriesIndex == seriesIndex);
        if (!exists || string.IsNullOrWhiteSpace(formula))
            return new CommandOutcome(false, "Invalid series or value reference.");

        var normalized = formula.Trim().TrimStart('=');
        if (chart.VerbatimSeriesFormulas?.LastOrDefault(entry => entry.SeriesIndex == seriesIndex)?.ValFormula == normalized)
            return new CommandOutcome(true, IsNoOp: true);

        _previousMappings = chart.SeriesColumnMappings;
        _previousFormulas = chart.VerbatimSeriesFormulas;
        _applied = true;
        // Keep every original series identity when the writer emits the independent reference.
        if (!snapshot && !chart.SeriesInRows)
            chart.SeriesColumnMappings = columns.Select(column =>
                new ChartSeriesColumnMapping(column.SeriesIndex, column.Column)).ToList();
        var formulas = (chart.VerbatimSeriesFormulas ?? []).ToList();
        var position = formulas.FindLastIndex(entry => entry.SeriesIndex == seriesIndex);
        if (position < 0)
            formulas.Add(new ChartSeriesVerbatimFormulas(seriesIndex, normalized, null, null));
        else
            formulas[position] = formulas[position] with { ValFormula = normalized, ValCacheXml = null };
        chart.VerbatimSeriesFormulas = formulas;
        return new CommandOutcome(true, AffectedCells: [chart.DataRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied || !ChartCommandGuards.TryFindChart(ctx.GetSheet(sheetId), chartId, out var chart))
            return;
        chart.SeriesColumnMappings = _previousMappings ?? [];
        chart.VerbatimSeriesFormulas = _previousFormulas;
        _applied = false;
    }
}
