using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Fills from the active sheet's seeds and repeats the resulting cells on grouped sheets.</summary>
public sealed class GroupedAutofillCommand(
    SheetId activeSheetId,
    IReadOnlyCollection<SheetId> sheetIds,
    IReadOnlyList<(GridRange Source, GridRange Destination)> ranges) : IWorkbookCommand, IEstimatesMemory
{
    private CompositeWorkbookCommand? _activeFill;
    private GroupedEditCellsCommand? _otherEdits;

    public string Label => "Fill Series";

    public int EstimatedBytes => (int)Math.Min(int.MaxValue,
        (long)(_activeFill?.EstimatedBytes ?? 0) + (_otherEdits?.EstimatedBytes ?? 0));

    public CommandOutcome Apply(ICommandContext ctx)
    {
        _otherEdits = null;
        var activeFill = new CompositeWorkbookCommand(Label, ranges.Select(pair =>
            (IWorkbookCommand)new AutofillCommand(activeSheetId, pair.Source, pair.Destination)).ToList());
        _activeFill = activeFill;
        var fill = activeFill.Apply(ctx);
        if (!fill.Success || fill.IsNoOp)
            return fill;

        try
        {
            var sheet = ctx.GetSheet(activeSheetId);
            var edits = new List<(CellAddress Address, Cell NewCell)>();
            foreach (var (_, destination) in ranges)
            foreach (var address in destination.AllCells())
                if (sheet.GetCell(address) is { } cell)
                    edits.Add((address, cell.Clone()));

            _otherEdits = new GroupedEditCellsCommand(
                sheetIds.Where(id => id != activeSheetId).ToArray(), activeSheetId, edits);
            var grouped = _otherEdits.Apply(ctx);
            if (!grouped.Success)
            {
                activeFill.Revert(ctx);
                _activeFill = null;
                _otherEdits = null;
                return grouped;
            }

            return new CommandOutcome(true, AffectedCells:
                (fill.AffectedCells ?? []).Concat(grouped.AffectedCells ?? []).ToArray());
        }
        catch
        {
            _otherEdits?.Revert(ctx);
            activeFill.Revert(ctx);
            _activeFill = null;
            _otherEdits = null;
            throw;
        }
    }

    public void Revert(ICommandContext ctx)
    {
        _otherEdits?.Revert(ctx);
        _activeFill?.Revert(ctx);
    }
}
