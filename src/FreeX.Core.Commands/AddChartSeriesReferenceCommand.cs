using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Adds an independently referenced series to a chart.</summary>
public sealed class AddChartSeriesReferenceCommand(
    SheetId sheetId, Guid chartId, string nameFormula, string valuesFormula) : IWorkbookCommand
{
    private List<ChartSeriesColumnMapping>? _mappings;
    private List<ChartSeriesVerbatimFormulas>? _formulas;
    private List<ChartSeriesNameOverride>? _names;
    private List<ChartEmbeddedSeriesData>? _embedded;
    private List<int>? _plotOrder;
    private List<ChartStockDataReference>? _stockReferences;
    private bool _applied;
    private ChartRowSeriesReferenceConversion? _rowConversion;

    public string Label => "Add Chart Series";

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
            string.IsNullOrWhiteSpace(nameFormula) || string.IsNullOrWhiteSpace(valuesFormula))
            return new CommandOutcome(false, "This chart does not support the supplied series references.");

        var isSnapshot = chart.EmbeddedSeriesData is { Count: > 0 } && chart.SeriesColumnMappings.Count == 0 &&
            chart.DataRange.RowCount <= (chart.FirstRowIsHeader ? 1u : 0u);
        if (chart.SeriesInRows && !isSnapshot)
        {
            if (chart.DataRange.RowCount <= (chart.FirstColIsCategories ? 1u : 0u) ||
                chart.DataRange.ColCount <= (chart.FirstRowIsHeader ? 1u : 0u))
                return new CommandOutcome(false, "The chart has no series.");
            _rowConversion = ChartRowSeriesReferenceConversion.Convert(chart, ctx.GetSheet(chart.DataRange.Start.Sheet), sheet);
        }

        var first = chart.DataRange.Start.Col + (chart.FirstColIsCategories ? 1u : 0u);
        var columns = ChartSeriesColumnPolicy.GetCurrentSeriesColumns(chart, first, chart.DataRange.End.Col);
        var snapshot = chart.EmbeddedSeriesData is { Count: > 0 } && chart.SeriesColumnMappings.Count == 0 &&
            chart.DataRange.RowCount <= (chart.FirstRowIsHeader ? 1u : 0u);
        if (!snapshot && columns.Count == 0)
            return new CommandOutcome(false, "The chart has no series.");

        _mappings = chart.SeriesColumnMappings;
        _formulas = chart.VerbatimSeriesFormulas;
        _names = chart.SeriesNameOverrides;
        _embedded = chart.EmbeddedSeriesData;
        _plotOrder = chart.SeriesPlotOrder;
        _stockReferences = chart.StockDataReferences;
        chart.StockDataReferences = [];
        _applied = true;
        var index = snapshot ? chart.EmbeddedSeriesData!.Max(item => item.SeriesIndex) + 1
            : columns.Max(item => item.SeriesIndex) + 1;
        if (snapshot)
            // Keep the chart exportable if all original series are subsequently removed.
            // Live values are resolved from valuesFormula by the renderer and XLSX writer.
            chart.EmbeddedSeriesData = [.. chart.EmbeddedSeriesData!, new(index, null, [], [null])];
        else
            chart.SeriesColumnMappings = [
                .. columns.Select(column => new ChartSeriesColumnMapping(column.SeriesIndex, column.Column)),
                new(index, columns[0].Column)];
        var category = chart.VerbatimSeriesFormulas?.Select(entry => entry.CatFormula)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        chart.VerbatimSeriesFormulas = [.. (chart.VerbatimSeriesFormulas ?? []),
            new(index, valuesFormula.Trim().TrimStart('='), category, null)];
        chart.SeriesNameOverrides = [.. chart.SeriesNameOverrides,
            new(index, nameFormula.Trim().TrimStart('='))];
        if (chart.SeriesPlotOrder.Count > 0)
            chart.SeriesPlotOrder = [.. chart.SeriesPlotOrder, index];
        return new CommandOutcome(true, AffectedCells: [chart.DataRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied || !ChartCommandGuards.TryFindChart(ctx.GetSheet(sheetId), chartId, out var chart))
            return;
        chart.SeriesColumnMappings = _mappings ?? [];
        chart.VerbatimSeriesFormulas = _formulas;
        chart.SeriesNameOverrides = _names ?? [];
        chart.EmbeddedSeriesData = _embedded;
        chart.SeriesPlotOrder = _plotOrder ?? [];
        chart.StockDataReferences = _stockReferences ?? [];
        _rowConversion?.Restore(chart);
        _rowConversion = null;
        _applied = false;
    }
}
