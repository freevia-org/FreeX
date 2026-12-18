using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Changes the name and independent X, Y and size references of an XY series.</summary>
public sealed class SetChartXySeriesReferencesCommand(
    SheetId sheetId, Guid chartId, int seriesIndex, string? name, string x, string y, string? size) : IWorkbookCommand
{
    private ChartXySeriesReferenceConversion? _conversion;
    private List<ChartSeriesVerbatimFormulas>? _formulas;
    private List<ChartSeriesNameOverride>? _names;
    private bool _applied;

    public string Label => "Edit XY Chart Series";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(sheetId);
        if (!ChartCommandGuards.TryFindChart(sheet, chartId, out var chart))
            return ChartCommandGuards.ChartNotFound();
        if (ChartCommandGuards.RejectIfEditObjectsBlocked(sheet, chart) is { } blocked)
            return blocked;
        if (chart.IsPivotChart)
            return ChartCommandGuards.SelectedChartIsPivotChart();
        if (chart.Type is not (ChartType.Scatter or ChartType.Bubble) || string.IsNullOrWhiteSpace(x) ||
            string.IsNullOrWhiteSpace(y) || (chart.Type == ChartType.Bubble && string.IsNullOrWhiteSpace(size)))
            return new(false, "Invalid XY series references.");
        var snapshot = chart.EmbeddedSeriesData is { Count: > 0 } &&
            chart.DataRange.RowCount <= (chart.FirstRowIsHeader ? 1u : 0u);
        var count = ChartTypeSupport.GetDataSeriesCount(chart);
        if (seriesIndex < 0 || (snapshot ? !chart.EmbeddedSeriesData!.Any(item => item.SeriesIndex == seriesIndex) : seriesIndex >= count))
            return new(false, "Series index is out of range.");
        if (!snapshot)
            _conversion = ChartXySeriesReferenceConversion.Convert(chart, ctx.GetSheet(chart.DataRange.Start.Sheet), sheet);
        _formulas = chart.VerbatimSeriesFormulas;
        _names = chart.SeriesNameOverrides;
        _applied = true;
        var formulas = (_formulas ?? []).ToList();
        var position = formulas.FindLastIndex(item => item.SeriesIndex == seriesIndex);
        static string Normalize(string value) => value.Trim().TrimStart('=');
        var entry = new ChartSeriesVerbatimFormulas(seriesIndex, Normalize(y), Normalize(x), null,
            chart.Type == ChartType.Bubble ? Normalize(size!) : null);
        if (position < 0) formulas.Add(entry); else formulas[position] = entry;
        chart.VerbatimSeriesFormulas = formulas;
        if (!string.IsNullOrWhiteSpace(name))
            chart.SeriesNameOverrides = chart.SeriesNameOverrides.Where(item => item.SeriesIndex != seriesIndex)
                .Append(new(seriesIndex, Normalize(name))).ToList();
        return new(true, AffectedCells: [chart.DataRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied || !ChartCommandGuards.TryFindChart(ctx.GetSheet(sheetId), chartId, out var chart))
            return;
        chart.VerbatimSeriesFormulas = _formulas;
        chart.SeriesNameOverrides = _names ?? [];
        _conversion?.Restore(chart);
        _conversion = null;
        _applied = false;
    }
}
