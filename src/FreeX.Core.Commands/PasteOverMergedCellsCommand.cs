using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Runs ahead of a multi-cell paste and settles the merged cells already in the pasted area the
/// way Excel does (COM-verified). A merge the paste only partly covers refuses the paste. A merge
/// it covers whole is replaced when the paste carries formatting, and refuses a values-only
/// paste unless the copied cells have the same merge there. Without this, the values that land on
/// a merge's hidden cells were silently dropped.
/// </summary>
public sealed class PasteOverMergedCellsCommand : IWorkbookCommand
{
    public const string PartialMergeMessage = "We can't do that to a merged cell.";
    public const string MergeSizeMessage = "To do this, all the merged cells need to be the same size.";

    private readonly IReadOnlyList<GridRange> _targets;
    private readonly bool _carriesFormatting;
    private readonly IReadOnlyCollection<GridRange> _sourceMergesAtTarget;
    private List<GridRange>? _removed;

    public string Label => "Paste";

    /// <param name="targets">The pasted rectangle on each sheet the paste writes to.</param>
    /// <param name="carriesFormatting">Whether the paste writes the copied cells' formatting.</param>
    /// <param name="sourceMergesAtTarget">The copied cells' merges, moved to where the paste puts them.</param>
    public PasteOverMergedCellsCommand(
        IReadOnlyList<GridRange> targets,
        bool carriesFormatting,
        IReadOnlyCollection<GridRange> sourceMergesAtTarget)
    {
        _targets = targets;
        _carriesFormatting = carriesFormatting;
        _sourceMergesAtTarget = sourceMergesAtTarget;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var toRemove = new List<GridRange>();
        foreach (var target in _targets)
        {
            var sheet = ctx.GetSheet(target.Start.Sheet);
            foreach (var merge in sheet.MergedRegions)
            {
                if (!merge.Overlaps(target))
                    continue;
                if (!target.Contains(merge))
                    return new CommandOutcome(false, PartialMergeMessage);
                if (_carriesFormatting)
                    toRemove.Add(merge);
                else if (!_sourceMergesAtTarget.Contains(RemapToSheet(merge, _targets[0].Start.Sheet)))
                    return new CommandOutcome(false, MergeSizeMessage);
            }
        }

        if (toRemove.Count == 0)
            return new CommandOutcome(true, IsNoOp: true);

        foreach (var merge in toRemove)
        {
            var sheet = ctx.GetSheet(merge.Start.Sheet);
            if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.FormatCells) is { } rejection)
                return rejection;
        }

        foreach (var merge in toRemove)
            ctx.GetSheet(merge.Start.Sheet).RemoveMergedRegion(merge);
        _removed = toRemove;
        return new CommandOutcome(true, AffectedCells: toRemove.SelectMany(merge => merge.AllCells()).ToList());
    }

    public void Revert(ICommandContext ctx)
    {
        if (_removed is null)
            return;

        foreach (var merge in _removed)
        {
            var sheet = ctx.GetSheet(merge.Start.Sheet);
            if (!sheet.MergedRegions.Contains(merge))
                sheet.AddMergedRegion(merge);
        }

        _removed = null;
    }

    private static GridRange RemapToSheet(GridRange range, SheetId sheetId) =>
        new(new CellAddress(sheetId, range.Start.Row, range.Start.Col), new CellAddress(sheetId, range.End.Row, range.End.Col));
}

/// <summary>
/// Runs ahead of a cut and paste. Excel (COM-verified) unmerges every merge the moved cells land
/// on, even one they only partly cover, and puts the moved cells in place. A merge that moves with
/// the cut cells is left to the move.
/// </summary>
public sealed class UnmergeMoveDestinationCommand : IWorkbookCommand
{
    private readonly GridRange _sourceRange;
    private readonly GridRange _target;
    private List<GridRange>? _removed;

    public string Label => "Cut and Paste";

    public UnmergeMoveDestinationCommand(GridRange sourceRange, GridRange target)
    {
        _sourceRange = sourceRange;
        _target = target;
    }

    /// <summary>The merges a move of <paramref name="sourceRange"/> onto <paramref name="target"/> would unmerge.</summary>
    public static IReadOnlyList<GridRange> MergesUnder(Sheet destinationSheet, GridRange sourceRange, GridRange target) =>
        destinationSheet.MergedRegions
            .Where(merge => merge.Overlaps(target) && !(merge.Start.Sheet == sourceRange.Start.Sheet && sourceRange.Contains(merge)))
            .ToList();

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_target.Start.Sheet);
        var merges = MergesUnder(sheet, _sourceRange, _target);
        if (merges.Count == 0)
            return new CommandOutcome(true, IsNoOp: true);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.FormatCells) is { } rejection)
            return rejection;

        foreach (var merge in merges)
            sheet.RemoveMergedRegion(merge);
        _removed = merges.ToList();
        return new CommandOutcome(true, AffectedCells: merges.SelectMany(merge => merge.AllCells()).ToList());
    }

    public void Revert(ICommandContext ctx)
    {
        if (_removed is null)
            return;

        var sheet = ctx.GetSheet(_target.Start.Sheet);
        foreach (var merge in _removed)
        {
            if (!sheet.MergedRegions.Contains(merge))
                sheet.AddMergedRegion(merge);
        }

        _removed = null;
    }
}
