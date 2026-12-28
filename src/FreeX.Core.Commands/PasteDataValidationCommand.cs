using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed class PasteDataValidationCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly GridRange _sourceRange;
    private readonly CellAddress _destination;
    private readonly GridRange? _destinationRange;
    private readonly bool _transpose;
    private readonly IReadOnlyList<GridRange>? _sourceAreas;
    private readonly List<DataValidation>? _sourceValidations;
    private readonly string? _sourceSheetName;
    private IReadOnlyList<GridRange>? _includedSourceRanges;
    private IReadOnlyList<GridRange>? _destinationRanges;
    private List<DataValidation>? _previous;

    public string Label => "Paste Data Validation";

    // R78-commands-paste-special-5-4: `sourceAreas`, when supplied with more than one area,
    // records every individually Ctrl+clicked area of a multi-area source selection (mirroring
    // InternalClipboard.SourceAreas in MainWindow.ClipboardCommands.cs). `sourceRange` remains
    // only the BOUNDING BOX of those areas, so without this, a rule that only overlaps the gap
    // between disjoint areas (never part of the selection) would still be treated as "copied" and
    // cloned onto the destination.
    public PasteDataValidationCommand(SheetId sheetId, GridRange sourceRange, CellAddress destination, bool transpose, IReadOnlyList<GridRange>? sourceAreas = null,
        IReadOnlyList<DataValidation>? sourceValidationsOverride = null, string? sourceSheetNameOverride = null)
    {
        _sheetId = sheetId;
        _sourceRange = sourceRange;
        _destination = destination;
        _transpose = transpose;
        _sourceAreas = sourceAreas is { Count: > 1 } ? sourceAreas : null;
        if (sourceValidationsOverride is not null)
        {
            ArgumentNullException.ThrowIfNull(sourceSheetNameOverride);
            _sourceValidations = sourceValidationsOverride.Select(DataValidationCopySupport.CloneValidation).ToList();
            _sourceSheetName = sourceSheetNameOverride;
        }
    }

    // R34-commands-paste-special-3-2: when the caller knows the full destination selection (not
    // just its top-left anchor), this overload lets the paste tile the copied validation rule(s)
    // across every whole repeat of the source range that fits the selection -- mirroring how
    // PasteCommandFactory.CreateInternalPasteCommand tiles Values/Formulas/Formats/All onto a
    // destination selection that is a whole multiple of the copied range, instead of only ever
    // filling the selection's first (top-left) cell.
    public PasteDataValidationCommand(SheetId sheetId, GridRange sourceRange, GridRange destinationRange, bool transpose, IReadOnlyList<GridRange>? sourceAreas = null, IReadOnlyList<GridRange>? destinationRanges = null,
        IReadOnlyList<GridRange>? includedSourceRanges = null,
        IReadOnlyList<DataValidation>? sourceValidationsOverride = null, string? sourceSheetNameOverride = null)
        : this(sheetId, sourceRange, destinationRange.Start, transpose, sourceAreas, sourceValidationsOverride, sourceSheetNameOverride)
    {
        _destinationRange = destinationRange;
        _destinationRanges = destinationRanges;
        _includedSourceRanges = includedSourceRanges;
    }

    public CommandOutcome Apply(ICommandContext ctx) => ApplyCore(ctx, captureUndo: true, sourceRulesOverride: null);

    // A caller owning a single sheet-wide snapshot can batch several transfers without
    // retaining a separate copy of the complete validation list for each transfer.
    internal CommandOutcome ApplyWithoutUndo(ICommandContext ctx, IReadOnlyList<DataValidation> sourceRules) =>
        ApplyCore(ctx, captureUndo: false, sourceRules);

    private CommandOutcome ApplyCore(ICommandContext ctx, bool captureUndo, IReadOnlyList<DataValidation>? sourceRulesOverride)
    {
        if (_sourceRange.Start.Sheet != _sourceRange.End.Sheet || _destination.Sheet != _sheetId)
            return new CommandOutcome(false, "Paste validation source range or destination is invalid.");

        var sourceSheet = _sourceValidations is null ? ctx.GetSheet(_sourceRange.Start.Sheet) : null;
        var sourceSheetName = _sourceSheetName ?? sourceSheet!.Name;
        var targetSheet = ctx.GetSheet(_sheetId);
        // A formatting paste also queues validation transfer to replace destination rules.
        // With no rules on either sheet there is nothing to transfer or clear, even when
        // the destination is protected.
        if ((_sourceValidations?.Count ?? sourceSheet!.DataValidations.Count) == 0 && targetSheet.DataValidations.Count == 0)
            return new CommandOutcome(true, IsNoOp: true);

        if (CommandGuards.RejectIfProtected(targetSheet) is { } protectedOutcome)
            return protectedOutcome;

        var sourceRules = sourceRulesOverride ?? _sourceValidations ?? sourceSheet!.DataValidations
            .Select(DataValidationCopySupport.CloneValidation).ToList();
        var originals = captureUndo ? targetSheet.DataValidations.ToList() : null;
        _previous = captureUndo ? DataValidationListSnapshot.Capture(targetSheet) : null;
        // When a full destination selection was supplied, clear overlapping rules across the
        // whole selection (matching the tiled-paste footprint below); otherwise fall back to the
        // single-anchor footprint sized to the copied source range, as before.
        var footprints = _destinationRanges is { Count: > 0 } ranges
            ? ranges
            : new[] { _destinationRange is { } range
                ? PastePlacementPolicy.ExpandDestinationRange(_sourceRange, range, _transpose)
                : PastePlacementPolicy.GetDestinationRange(_sourceRange, _destination, _transpose) };
        // R52-commands-data-validation-apply-3-1/-3-2: a real Excel paste only supersedes
        // validation on the destination cells themselves -- a pre-existing rule whose AppliesTo
        // (or AdditionalRanges, per -3-2) merely overlaps the paste footprint must be shrunk to
        // its surviving (non-overlapping) portion(s), not deleted wholesale, or cells outside the
        // paste destination silently lose validation they were never part of pasting over.
        foreach (var footprint in footprints)
        {
            var clearRanges = _includedSourceRanges is { } included
                ? PastePlacementPolicy.MapIncludedRanges(_sourceRange, footprint, _transpose, included)
                : [footprint];
            foreach (var clearRange in clearRanges)
                ClearOverlappingValidationRanges(targetSheet, clearRange);
        }

        var tiles = footprints.SelectMany(range => PastePlacementPolicy.EnumerateClippedTiles(_sourceRange, range, _transpose));
        foreach (var (tileAnchor, sourceClip) in tiles)
        {
            foreach (var rule in sourceRules)
            {
                // A rule can be anchored purely by an AdditionalRanges entry (AppliesTo elsewhere,
                // or vice versa), so every range the rule covers must be checked against the copied
                // source, not just the primary AppliesTo range. Each overlapping piece becomes its
                // own pasted rule with a fresh AppliesTo and no stale AdditionalRanges copied along
                // (matching FormatPainterDataValidationCommand's includeAdditionalRanges:false).
                foreach (var sourceRuleRange in EnumerateRuleRanges(rule))
                {
                    foreach (var sourceIntersection in IntersectWithSource(sourceRuleRange))
                    {
                        if (!GridRange.TryIntersect(sourceIntersection, sourceClip, out var intersection))
                            continue;
                        var mappedRange = PastePlacementPolicy.MapRange(intersection, _sourceRange, tileAnchor, _transpose);
                        // Transpose swaps each relative reference's own (row,col) offset from the
                        // rule's own AppliesTo anchor onto the pasted rule's new anchor -- it is NOT
                        // the uniform per-cell translation PasteOffsetOp applies. Mirrors
                        // PasteConditionalFormatsCommand.CloneRuleForDestination's pasteOp selection
                        // (R56-commands-paste-special-5-1 / the CF sibling fix for this same anti-pattern),
                        // using this piece's own intersection.Start (source anchor) and mappedRange.Start
                        // (destination anchor) so a rule that only partially overlaps the copied range
                        // still transposes relative to its own anchor rather than the whole copied
                        // block's corner.
                        if (_transpose)
                        {
                            var sourcePiece = DataValidationCopySupport.CloneRebasedValidation(rule, intersection, sourceSheetName);
                            var pasteOp = new PasteTransposeOp(intersection.Start.Row, intersection.Start.Col,
                                mappedRange.Start.Row, mappedRange.Start.Col);
                            targetSheet.DataValidations.Add(DataValidationCopySupport.CloneValidation(
                                sourcePiece, mappedRange, targetSheet.Name, pasteOp, includeAdditionalRanges: false));
                        }
                        else
                        {
                            targetSheet.DataValidations.Add(DataValidationCopySupport.CloneRebasedValidation(
                                rule, mappedRange, targetSheet.Name));
                        }
                    }
                }
            }
        }

        // r256: pasting the same copied validation onto the same destination twice rebuilds an
        // identical rule list. This command's only mutation is that list -- Revert restores exactly
        // it -- so the whole-list comparison decides the no-op completely, which is what r221 said
        // was missing for want of an `_added` list. It ignores Id because every clone above is
        // minted with a fresh one by design (DataValidation.CloneWithNewIdentity).
        if (captureUndo && DataValidationListSnapshot.Unchanged(originals!, targetSheet.DataValidations))
        {
            DataValidationListSnapshot.Restore(targetSheet, originals!);
            _previous = null;
            return new CommandOutcome(true, IsNoOp: true);
        }

        return new CommandOutcome(true);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_previous is null)
            return;

        // r256: identity-preserving (Clone, not CloneValidation) -- undo must put the rules back
        // under the Ids they had, since rules are resolved by Id elsewhere.
        var sheet = ctx.GetSheet(_sheetId);
        sheet.DataValidations.Clear();
        foreach (var rule in _previous)
            sheet.DataValidations.Add(rule.Clone());
    }

    private static GridRange? Intersect(GridRange first, GridRange second) =>
        GridRange.TryIntersect(first, second, out var intersection) ? intersection : null;

    // R78-commands-paste-special-5-4: when _sourceAreas records a multi-area (Ctrl+click) source,
    // a rule's range is only "copied" over the portion(s) that overlap an ACTUAL copied area --
    // intersecting against the whole _sourceRange bounding box would also pick up a rule that only
    // touches the gap between disjoint areas, which was never part of the selection. With no (or a
    // single) area recorded, this is unchanged from intersecting against the whole bounding box.
    private IEnumerable<GridRange> IntersectWithSource(GridRange ruleRange)
    {
        foreach (var area in _sourceAreas ?? [_sourceRange])
        {
            if (!GridRange.TryIntersect(ruleRange, area, out var intersection))
                continue;
            foreach (var included in PastePlacementPolicy.IntersectIncludedRanges(intersection, _includedSourceRanges))
                yield return included;
        }
    }

    private static void ClearOverlappingValidationRanges(Sheet sheet, GridRange footprint)
    {
        for (var i = sheet.DataValidations.Count - 1; i >= 0; i--)
        {
            var rule = sheet.DataValidations[i];
            if (!rule.Overlaps(footprint))
                continue;

            sheet.DataValidations.RemoveAt(i);
            var remainingRanges = DataValidationRangeOperations.Subtract(rule, footprint);
            // includeAdditionalRanges:false -- each surviving fragment (from AppliesTo OR from an
            // AdditionalRanges entry, per -3-2) becomes its own standalone rule; carrying the
            // ORIGINAL rule's AdditionalRanges along would silently reintroduce the very range(s)
            // this loop just subtracted out.
            for (var r = remainingRanges.Count - 1; r >= 0; r--)
                sheet.DataValidations.Insert(i, DataValidationCopySupport.CloneRebasedValidation(rule, remainingRanges[r], sheet.Name));
        }
    }

    private static IEnumerable<GridRange> EnumerateRuleRanges(DataValidation rule)
    {
        yield return rule.AppliesTo;
        foreach (var range in rule.AdditionalRanges)
            yield return range;
    }

}
