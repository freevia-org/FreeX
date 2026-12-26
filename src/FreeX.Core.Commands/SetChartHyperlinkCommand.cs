using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed class SetChartHyperlinkCommand(SheetId sheetId, Guid chartId, DrawingObjectHyperlink? hyperlink) : IWorkbookCommand
{
    private DrawingObjectHyperlink? _previous;
    private bool _applied;

    public string Label => hyperlink is null ? "Remove Chart Hyperlink" : "Set Chart Hyperlink";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(sheetId);
        if (!ChartCommandGuards.TryFindChart(sheet, chartId, out var chart))
            return ChartCommandGuards.ChartNotFound();
        if (ChartCommandGuards.RejectIfEditObjectsBlocked(sheet, chart) is { } blocked)
            return blocked;
        if (hyperlink is not null && string.IsNullOrWhiteSpace(hyperlink.Target))
            return new CommandOutcome(false, "Hyperlink target is required.");
        if (chart.Hyperlink == hyperlink)
            return new CommandOutcome(true, AffectedCells: [], IsNoOp: true);

        _previous = chart.Hyperlink;
        chart.Hyperlink = hyperlink;
        _applied = true;
        return new CommandOutcome(true, AffectedCells: [chart.DataRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied || !ChartCommandGuards.TryFindChart(ctx.GetSheet(sheetId), chartId, out var chart))
            return;
        chart.Hyperlink = _previous;
        _applied = false;
    }
}
