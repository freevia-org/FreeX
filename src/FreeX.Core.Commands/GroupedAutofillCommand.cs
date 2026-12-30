using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Fills from the active sheet's seeds and repeats the resulting cells on grouped sheets.</summary>
public sealed class GroupedAutofillCommand(
    SheetId activeSheetId,
    IReadOnlyCollection<SheetId> sheetIds,
    IReadOnlyList<(GridRange Source, GridRange Destination)> ranges) : IWorkbookCommand, IEstimatesMemory
{
    private CompositeWorkbookCommand? _activeFill;
    private CompositeWorkbookCommand? _otherEdits;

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
        if (!fill.Success)
            return fill;

        try
        {
            var sheet = ctx.GetSheet(activeSheetId);
            var commands = new List<IWorkbookCommand>();
            foreach (var id in sheetIds.Distinct().Where(id => id != activeSheetId))
            {
                CellAddress OnSheet(CellAddress address) => new(id, address.Row, address.Col);
                var target = ctx.GetSheet(id);
                var addresses = ranges.SelectMany(pair => pair.Destination.AllCells()).Distinct().ToArray();
                var cells = addresses.Where(address => sheet.GetCell(address) is not null)
                    .Select(address => (OnSheet(address), sheet.GetCell(address)!.Clone())).ToList();
                Dictionary<CellAddress, T> Remap<T>(IReadOnlyDictionary<CellAddress, T> entries) =>
                    addresses.Where(entries.ContainsKey).ToDictionary(OnSheet, address => entries[address]);
                commands.Add(new PasteCellsCommand(id, cells, Remap(sheet.RichTextRuns),
                    Remap(sheet.Hyperlinks), Remap(sheet.HyperlinkMetadata), Remap(sheet.CellPhoneticGuides)));

                foreach (var (_, destination) in ranges)
                {
                    var targetRange = new GridRange(OnSheet(destination.Start), OnSheet(destination.End));
                    if (sheet.DataValidations.Count > 0 || target.DataValidations.Count > 0)
                        commands.Add(new PasteDataValidationCommand(id, destination, targetRange, transpose: false));
                    bool HasNotes(Sheet candidate, GridRange range) => range.AllCells().Any(address =>
                        candidate.Comments.ContainsKey(address) || candidate.ThreadedComments.ContainsKey(address));
                    if (HasNotes(target, targetRange))
                        commands.Add(new ClearCommentsCommand(id, targetRange));
                    if (HasNotes(sheet, destination))
                        commands.Add(new PasteCommentsCommand(id, destination, targetRange, transpose: false));
                }
            }
            _otherEdits = new CompositeWorkbookCommand(Label, commands);
            var grouped = _otherEdits.Apply(ctx);
            if (!grouped.Success)
            {
                activeFill.Revert(ctx);
                _activeFill = null;
                _otherEdits = null;
                return grouped;
            }

            return new CommandOutcome(true, AffectedCells:
                (fill.AffectedCells ?? []).Concat(grouped.AffectedCells ?? []).ToArray(),
                IsNoOp: fill.IsNoOp && grouped.IsNoOp);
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
