using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Adds an independently referenced scatter or bubble series.</summary>
public sealed class AddChartXySeriesReferencesCommand(
    SheetId sheetId, Guid chartId, string name, string x, string y, string? size) : IWorkbookCommand
{
    private ChartXySeriesReferenceConversion? _conversion;
    private List<ChartSeriesVerbatimFormulas>? _formulas;
    private List<ChartSeriesNameOverride>? _names;
    private List<ChartEmbeddedSeriesData>? _embedded;
    private List<int>? _order;
    private bool _applied;

    public string Label => "Add XY Chart Series";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(sheetId);
        if (!ChartCommandGuards.TryFindChart(sheet, chartId, out var chart))
            return ChartCommandGuards.ChartNotFound();
        if (ChartCommandGuards.RejectIfEditObjectsBlocked(sheet, chart) is { } blocked)
            return blocked;
        if (chart.IsPivotChart)
            return ChartCommandGuards.SelectedChartIsPivotChart();
        if (chart.Type is not (ChartType.Scatter or ChartType.Bubble) || string.IsNullOrWhiteSpace(name) ||
            string.IsNullOrWhiteSpace(x) || string.IsNullOrWhiteSpace(y) ||
            (chart.Type == ChartType.Bubble && string.IsNullOrWhiteSpace(size)))
            return new(false, "Invalid XY series references.");
        if (ChartTypeSupport.GetDataSeriesCount(chart) == 0)
            return new(false, "The chart has no series.");
        var snapshot = chart.EmbeddedSeriesData is { Count: > 0 } &&
            chart.DataRange.RowCount <= (chart.FirstRowIsHeader ? 1u : 0u);
        if (!snapshot)
            _conversion = ChartXySeriesReferenceConversion.Convert(chart, ctx.GetSheet(chart.DataRange.Start.Sheet), sheet);
        _formulas = chart.VerbatimSeriesFormulas;
        _names = chart.SeriesNameOverrides;
        _embedded = chart.EmbeddedSeriesData;
        _order = chart.SeriesPlotOrder;
        _applied = true;
        var index = _embedded!.Max(item => item.SeriesIndex) + 1;
        static string Normalize(string value) => value.Trim().TrimStart('=');
        chart.VerbatimSeriesFormulas = [.. (_formulas ?? []),
            new(index, Normalize(y), Normalize(x), null, chart.Type == ChartType.Bubble ? Normalize(size!) : null)];
        chart.SeriesNameOverrides = [.. (_names ?? []), new(index, Normalize(name))];
        chart.EmbeddedSeriesData = [.. _embedded!, new(index, null, [], [null])];
        if (_order is { Count: > 0 })
            chart.SeriesPlotOrder = [.. _order, index];
        return new(true, AffectedCells: [chart.DataRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied || !ChartCommandGuards.TryFindChart(ctx.GetSheet(sheetId), chartId, out var chart))
            return;
        chart.VerbatimSeriesFormulas = _formulas;
        chart.SeriesNameOverrides = _names ?? [];
        chart.EmbeddedSeriesData = _embedded;
        chart.SeriesPlotOrder = _order ?? [];
        _conversion?.Restore(chart);
        _conversion = null;
        _applied = false;
    }
}
