using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public enum FillCellsDirection
{
    Down,
    Right,
    Up,
    Left
}

public sealed class FillCellsCommand : IWorkbookCommand, IEstimatesMemory
{
    // R120-commands-undo-byte-budget-2: the undo snapshot holds a Cell clone plus style, hyperlink/
    // metadata, rich-text runs and phonetic guide PER FILL TARGET (see Apply below) -- this is
    // exactly the "fill a whole column" scenario the R119 fix (PasteCellsCommand et al.) was meant
    // to cover but missed. Without this, CommandBus's 50 MB undo byte-budget bills every fill at the
    // 200-byte IEstimatesMemory default regardless of size, so a large Fill Down never trips the
    // budget and only the 100-entry depth cap bounds the undo stack.
    private const int BytesPerCell = 300;

    private readonly SheetId _sheetId;
    private readonly GridRange _range;
    private readonly FillCellsDirection _direction;
    private List<(CellAddress Address, Cell? OldCell, StyleId? OldStyleOnly)>? _snapshot;
    private TableHeaderRenameTransaction? _headerRename;
    private List<(CellAddress Address, bool HadTarget, string? Target, bool HadMetadata, HyperlinkMetadata? Metadata)>? _hyperlinkSnapshot;
    private List<(CellAddress Address, bool HadRuns, IReadOnlyList<CellTextRun>? Runs)>? _richTextRunsSnapshot;
    private List<(CellAddress Address, bool HadPhoneticGuide, CellPhoneticGuide? PhoneticGuide)>? _phoneticGuideSnapshot;
    private List<GridRange>? _addedMerges;
    private List<DataValidation>? _validationSnapshot;

    public string Label => _direction switch
    {
        FillCellsDirection.Down => "Fill Down",
        FillCellsDirection.Right => "Fill Right",
        FillCellsDirection.Up => "Fill Up",
        FillCellsDirection.Left => "Fill Left",
        _ => "Fill"
    };

    /// <inheritdoc/>
    public int EstimatedBytes => (int)Math.Min(_range.CellCount * BytesPerCell + (_headerRename?.EstimatedBytes ?? 0), int.MaxValue);

    public FillCellsCommand(SheetId sheetId, GridRange range, FillCellsDirection direction)
    {
        _sheetId = sheetId;
        _range = range;
        _direction = direction;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        _validationSnapshot = null;
        var outcome = ApplyCells(ctx);
        if (!outcome.Success)
            return outcome;

        // Fill copies validation along with the source cells. Restrict each transfer to a
        // contiguous run of visible rows, so filtered-out rows keep their own validation.
        var sheet = ctx.GetSheet(_sheetId);
        if (sheet.DataValidations.Count == 0)
            return outcome;

        // Keep one undo snapshot for the entire fill, even for alternating filtered rows.
        var originals = sheet.DataValidations.ToList();
        _validationSnapshot = DataValidationListSnapshot.Capture(sheet);
        foreach (var (source, destination) in ValidationTransferRanges(sheet))
        {
            var command = new PasteDataValidationCommand(_sheetId, source, destination, transpose: false);
            var result = command.ApplyWithoutUndo(ctx, _validationSnapshot);
            if (!result.Success)
            {
                Revert(ctx);
                return result;
            }

        }

        var validationChanged = !DataValidationListSnapshot.Unchanged(_validationSnapshot, sheet.DataValidations);
        if (!validationChanged)
        {
            DataValidationListSnapshot.Restore(sheet, originals);
            _validationSnapshot = null;
        }

        return outcome.IsNoOp && validationChanged
            ? new CommandOutcome(true, AffectedCells: GetTargetAddresses().Where(a => !sheet.IsRowFilterHidden(a.Row)).ToArray())
            : outcome;
    }

    private CommandOutcome ApplyCells(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);

        // r164 remediation, destination-sized tiling with no ceiling: Fill Down/Right/Up/Left
        // (Ctrl+D/Ctrl+R) has the same shape already capped in the internal/external tiled paste,
        // Paste Link, the fill handle (AutofillCommand) and Fill > Series -- everything below sizes
        // from the DESTINATION selection, never from a bounded source range. GetTargetAddresses()
        // .ToList() materialises one CellAddress per target and the five per-cell undo snapshot
        // lists below add an entry each on top of that, so selecting a whole column and pressing
        // Ctrl+D asks for ~1.05 billion entries on the synchronous UI thread, which OOMs or hangs
        // with no warning. The guard sits at the very top of Apply because every one of those
        // sizing sites -- the target list, the snapshots, and the uniform-merge tiling path -- is
        // reached through it.
        if (_range.CellCount > PasteCommandFactory.MaxTiledPasteCellCount)
        {
            return new CommandOutcome(
                false,
                $"Fill range is too large ({_range.RowCount:N0} x {_range.ColCount:N0} = {_range.CellCount:N0} cells; the limit is {PasteCommandFactory.MaxTiledPasteCellCount:N0}). Select a smaller range and fill again.");
        }

        // Excel fills only the visible cells of a filtered range: rows the filter hides keep their
        // contents (a manually hidden row is still filled, as in Excel).
        var targets = GetTargetAddresses().Where(address => !sheet.IsRowFilterHidden(address.Row)).ToList();
        if (targets.Count == 0)
            return new CommandOutcome(false, "The fill range must include at least one target cell.");
        if (targets.Any(address => !CommandGuards.CanEditCell(ctx.Workbook, sheet, address)))
            return CommandGuards.RejectSheetProtected();
        if (CommandGuards.RejectIfSplitsArray(sheet, targets, allowDynamicSpillMemberWrite: true) is { } splitsArrayRejection)
            return splitsArrayRejection;
        if (CommandGuards.RejectIfWritesIntoPivot(sheet, targets) is { } pivotRejection)
            return pivotRejection;
        // Excel refuses to fill (Ctrl+D/Ctrl+R) across a merged region: the merge's non-anchor
        // cells must never receive independent content, and a fill that only partially covers a
        // merge would leave the merge's data model out of sync (mirrors AutofillCommand/MoveRangeCommand's merge guard).
        // The one shape Excel DOES allow through -- mirroring AutofillCommand's own
        // TryGetUniformMergeTileSize/ApplyMergeTiledFill carve-out -- is when the merges
        // overlapping the selection are ALL the same size and exactly tile the selection with
        // no gaps/partial overlaps (e.g. a "Q1" header merged across A1:B1 stacked over a
        // second, identically-sized A2:B2 merge): that retiles the merged anchor content
        // instead of refusing outright.
        _headerRename = TableHeaderRenameTransaction.Capture(ctx, targets);
        var overlappingMerges = sheet.MergedRegions.Where(region => _range.Overlaps(region)).ToList();
        if (overlappingMerges.Count > 0)
        {
            var tileSpan = TryGetUniformMergeTileSpan(overlappingMerges);
            if (tileSpan is not null)
                return FinishHeaderRename(ctx, ApplyMergeTiledFill(ctx, sheet, overlappingMerges, tileSpan.Value));

            // Excel (COM-verified): merges that sit wholly inside the source edge (e.g. A1:B1 when
            // filling A1:C4 down) are copied to every filled row or column along with the content.
            // Any other merge in the way refuses the fill.
            if (!overlappingMerges.All(IsInsideSourceEdge))
                return new CommandOutcome(false, "Cannot fill a range that intersects merged cells.");

            var targetLines = targets.Select(target => IsVertical ? target.Row : target.Col).Distinct().ToList();
            _addedMerges = [.. overlappingMerges.SelectMany(merge => targetLines.Select(line => IsVertical
                ? new GridRange(new CellAddress(_sheetId, line, merge.Start.Col), new CellAddress(_sheetId, line, merge.End.Col))
                : new GridRange(new CellAddress(_sheetId, merge.Start.Row, line), new CellAddress(_sheetId, merge.End.Row, line))))];
        }

        _snapshot = [];
        _hyperlinkSnapshot = [];
        _richTextRunsSnapshot = [];
        _phoneticGuideSnapshot = [];
        foreach (var target in targets)
        {
            _snapshot.Add((target, sheet.GetCell(target)?.Clone(), sheet.GetStyleOnly(target.Row, target.Col)));
            _hyperlinkSnapshot.Add((
                target,
                sheet.Hyperlinks.TryGetValue(target, out var oldTarget),
                oldTarget,
                sheet.HyperlinkMetadata.TryGetValue(target, out var oldMetadata),
                oldMetadata));
            _richTextRunsSnapshot.Add((
                target,
                sheet.RichTextRuns.TryGetValue(target, out var oldRuns),
                oldRuns));
            _phoneticGuideSnapshot.Add((
                target,
                sheet.CellPhoneticGuides.TryGetValue(target, out var oldPhoneticGuide),
                oldPhoneticGuide));

            var source = GetSourceAddress(target);
            var sourceCell = sheet.GetCell(source);
            if (sourceCell is null)
            {
                sheet.ClearCell(target);
                if (sheet.GetStyleOnly(source.Row, source.Col) is { } sourceStyleOnly)
                    sheet.SetStyleOnly(target.Row, target.Col, sourceStyleOnly);
                else
                    sheet.ClearStyleOnly(target.Row, target.Col);
                sheet.Hyperlinks.Remove(target);
                sheet.HyperlinkMetadata.Remove(target);
                sheet.RichTextRuns.Remove(target);
                sheet.CellPhoneticGuides.Remove(target);
                continue;
            }

            sheet.SetCell(target, CloneForTarget(sourceCell, source, target, sheet.Name));
            if (sheet.Hyperlinks.TryGetValue(source, out var sourceTarget))
                sheet.Hyperlinks[target] = sourceTarget;
            else
                sheet.Hyperlinks.Remove(target);

            if (sheet.HyperlinkMetadata.TryGetValue(source, out var sourceMetadata))
                sheet.HyperlinkMetadata[target] = sourceMetadata;
            else
                sheet.HyperlinkMetadata.Remove(target);

            if (sheet.RichTextRuns.TryGetValue(source, out var sourceRuns))
                sheet.RichTextRuns[target] = sourceRuns;
            else
                sheet.RichTextRuns.Remove(target);

            if (sheet.CellPhoneticGuides.TryGetValue(source, out var sourcePhoneticGuide))
                sheet.CellPhoneticGuides[target] = sourcePhoneticGuide;
            else
                sheet.CellPhoneticGuides.Remove(target);

            // Excel Fill Cells leaves the destination's notes and threaded comments in place.
        }

        foreach (var merge in _addedMerges ?? [])
            sheet.AddMergedRegion(merge);

        // r237: complete because it walks EVERY snapshot this command keeps. That is not a
        // coincidence of care -- the undo snapshots ARE, by construction, the full record of
        // what the command writes, so undo-completeness and no-op-completeness are the same
        // list. R237_NoOpDecisionUsesEverySnapshotContractTests holds that invariant: add a
        // sixth snapshot field without extending NothingChanged and the build stays green but
        // the contract fails.
        var outcome = NothingChanged(sheet)
            ? new CommandOutcome(true, IsNoOp: true)
            : new CommandOutcome(true, AffectedCells: targets);
        return FinishHeaderRename(ctx, outcome);
    }

    private CommandOutcome FinishHeaderRename(ICommandContext ctx, CommandOutcome outcome)
    {
        if (!outcome.Success || outcome.IsNoOp) return outcome;
        try { _headerRename?.Apply(ctx); }
        catch (InvalidOperationException ex) { Revert(ctx); return new CommandOutcome(false, ex.Message); }
        return outcome with { AffectedCells = (outcome.AffectedCells ?? []).Concat(_headerRename?.Affected ?? []).Distinct().ToArray() };
    }

    public void Revert(ICommandContext ctx)
    {
        if (_validationSnapshot is not null)
        {
            DataValidationListSnapshot.Restore(ctx.GetSheet(_sheetId), _validationSnapshot);
            _validationSnapshot = null;
        }

        if (_snapshot is null)
            return;

        _headerRename?.Revert();
        var sheet = ctx.GetSheet(_sheetId);
        foreach (var merge in _addedMerges ?? [])
            sheet.RemoveMergedRegion(merge);
        foreach (var (address, oldCell, oldStyleOnly) in _snapshot)
        {
            if (oldCell is null)
            {
                sheet.ClearCell(address);
                RestoreStyleOnly(sheet, address, oldStyleOnly);
            }
            else
            {
                sheet.SetCell(address, oldCell.Clone());
            }
        }

        if (_hyperlinkSnapshot is null)
            return;

        foreach (var (address, hadTarget, target, hadMetadata, metadata) in _hyperlinkSnapshot)
        {
            if (hadTarget && target is not null)
                sheet.Hyperlinks[address] = target;
            else
                sheet.Hyperlinks.Remove(address);

            if (hadMetadata && metadata is not null)
                sheet.HyperlinkMetadata[address] = metadata;
            else
                sheet.HyperlinkMetadata.Remove(address);
        }

        if (_richTextRunsSnapshot is null)
            return;

        foreach (var (address, hadRuns, runs) in _richTextRunsSnapshot)
        {
            if (hadRuns && runs is not null)
                sheet.RichTextRuns[address] = runs;
            else
                sheet.RichTextRuns.Remove(address);
        }

        if (_phoneticGuideSnapshot is not null)
        {
            foreach (var (address, hadPhoneticGuide, phoneticGuide) in _phoneticGuideSnapshot)
            {
                if (hadPhoneticGuide && phoneticGuide is not null)
                    sheet.CellPhoneticGuides[address] = phoneticGuide;
                else
                    sheet.CellPhoneticGuides.Remove(address);
            }
        }


    }

    private IEnumerable<(GridRange Source, GridRange Destination)> ValidationTransferRanges(Sheet sheet)
    {
        // The merged-cell path copies whole tiles from the source edge, not individual rows
        // or columns. Map each destination tile to its corresponding source tile.
        var merge = sheet.MergedRegions.FirstOrDefault(region => _range.Overlaps(region));
        if (merge != default)
        {
            var rows = _range.RowCount / merge.RowCount;
            var cols = _range.ColCount / merge.ColCount;
            GridRange Tile(uint row, uint col)
            {
                var start = new CellAddress(_sheetId, _range.Start.Row + row * merge.RowCount, _range.Start.Col + col * merge.ColCount);
                return new GridRange(start, new CellAddress(_sheetId, start.Row + merge.RowCount - 1, start.Col + merge.ColCount - 1));
            }

            for (uint row = 0; row < rows; row++)
            for (uint col = 0; col < cols; col++)
            {
                if ((_direction == FillCellsDirection.Down && row == 0) ||
                    (_direction == FillCellsDirection.Up && row == rows - 1) ||
                    (_direction == FillCellsDirection.Right && col == 0) ||
                    (_direction == FillCellsDirection.Left && col == cols - 1))
                    continue;

                var sourceRow = _direction == FillCellsDirection.Down ? 0u : _direction == FillCellsDirection.Up ? rows - 1 : row;
                var sourceCol = _direction == FillCellsDirection.Right ? 0u : _direction == FillCellsDirection.Left ? cols - 1 : col;
                yield return (Tile(sourceRow, sourceCol), Tile(row, col));
            }
            yield break;
        }

        var vertical = _direction is FillCellsDirection.Down or FillCellsDirection.Up;
        var firstRow = _range.Start.Row + (_direction == FillCellsDirection.Down ? 1u : 0u);
        var lastRow = _range.End.Row - (_direction == FillCellsDirection.Up ? 1u : 0u);
        var firstCol = _range.Start.Col + (_direction == FillCellsDirection.Right ? 1u : 0u);
        var lastCol = _range.End.Col - (_direction == FillCellsDirection.Left ? 1u : 0u);
        if (firstRow > lastRow || firstCol > lastCol)
            yield break;

        for (var row = firstRow; row <= lastRow;)
        {
            if (sheet.IsRowFilterHidden(row))
            {
                row++;
                continue;
            }

            var start = row++;
            while (row <= lastRow && !sheet.IsRowFilterHidden(row))
                row++;
            var end = row - 1;
            var source = vertical
                ? new GridRange(
                    new CellAddress(_sheetId, _direction == FillCellsDirection.Down ? _range.Start.Row : _range.End.Row, firstCol),
                    new CellAddress(_sheetId, _direction == FillCellsDirection.Down ? _range.Start.Row : _range.End.Row, lastCol))
                : new GridRange(
                    new CellAddress(_sheetId, start, _direction == FillCellsDirection.Right ? _range.Start.Col : _range.End.Col),
                    new CellAddress(_sheetId, end, _direction == FillCellsDirection.Right ? _range.Start.Col : _range.End.Col));
            yield return (source, new GridRange(new CellAddress(_sheetId, start, firstCol), new CellAddress(_sheetId, end, lastCol)));
        }
    }

    private IEnumerable<CellAddress> GetTargetAddresses()
    {
        switch (_direction)
        {
            case FillCellsDirection.Down:
                for (uint row = _range.Start.Row + 1; row <= _range.End.Row; row++)
                for (uint col = _range.Start.Col; col <= _range.End.Col; col++)
                    yield return new CellAddress(_sheetId, row, col);
                break;
            case FillCellsDirection.Right:
                for (uint row = _range.Start.Row; row <= _range.End.Row; row++)
                for (uint col = _range.Start.Col + 1; col <= _range.End.Col; col++)
                    yield return new CellAddress(_sheetId, row, col);
                break;
            case FillCellsDirection.Up:
                for (uint row = _range.Start.Row; row < _range.End.Row; row++)
                for (uint col = _range.Start.Col; col <= _range.End.Col; col++)
                    yield return new CellAddress(_sheetId, row, col);
                break;
            case FillCellsDirection.Left:
                for (uint row = _range.Start.Row; row <= _range.End.Row; row++)
                for (uint col = _range.Start.Col; col < _range.End.Col; col++)
                    yield return new CellAddress(_sheetId, row, col);
                break;
        }
    }

    private CellAddress GetSourceAddress(CellAddress target) => _direction switch
    {
        FillCellsDirection.Down => new CellAddress(_sheetId, _range.Start.Row, target.Col),
        FillCellsDirection.Right => new CellAddress(_sheetId, target.Row, _range.Start.Col),
        FillCellsDirection.Up => new CellAddress(_sheetId, _range.End.Row, target.Col),
        FillCellsDirection.Left => new CellAddress(_sheetId, target.Row, _range.End.Col),
        _ => target
    };

    private static void RestoreStyleOnly(Sheet sheet, CellAddress address, StyleId? styleId)
    {
        if (styleId.HasValue)
            sheet.SetStyleOnly(address.Row, address.Col, styleId.Value);
        else
            sheet.ClearStyleOnly(address.Row, address.Col);
    }

    /// <summary>
    /// The uniform-merge-tile shape that lets a fill go through instead of being refused: every
    /// merged region overlapping <see cref="_range"/> must be the same size, and together they
    /// must exactly tile the whole selection (no gaps, no partial-overlap merges, no merge that
    /// straddles a tile boundary). Mirrors AutofillCommand's TryGetUniformMergeTileSize, adapted
    /// to FillCellsCommand's model where the whole selection (not just a separate source range)
    /// is pre-populated with equal-size merges.
    /// </summary>
    private (uint RowSpan, uint ColSpan)? TryGetUniformMergeTileSpan(IReadOnlyList<GridRange> overlappingMerges)
    {
        var rowSpan = overlappingMerges[0].RowCount;
        var colSpan = overlappingMerges[0].ColCount;
        if (overlappingMerges.Any(merge => merge.RowCount != rowSpan || merge.ColCount != colSpan))
            return null;
        if (_range.RowCount % rowSpan != 0 || _range.ColCount % colSpan != 0)
            return null;

        var expectedTileCount = (_range.RowCount / rowSpan) * (_range.ColCount / colSpan);
        if (overlappingMerges.Count != expectedTileCount)
            return null;

        foreach (var merge in overlappingMerges)
        {
            if (!_range.Contains(merge))
                return null;
            if ((merge.Start.Row - _range.Start.Row) % rowSpan != 0 || (merge.Start.Col - _range.Start.Col) % colSpan != 0)
                return null;
        }

        return (rowSpan, colSpan);
    }

    /// <summary>
    /// Handles the merged-cell fill shape <see cref="TryGetUniformMergeTileSpan"/> allows
    /// through: for each tile NOT on the source edge (row 0 for Down, last row for Up, col 0 for
    /// Right, last col for Left), copies the same-tile-column/row source tile's anchor content
    /// into the target tile's anchor, exactly like the plain per-cell fill path but at merge-tile
    /// granularity. A tile's non-anchor cells are never touched, matching the invariant that only
    /// a merge's top-left anchor cell holds a value.
    /// </summary>
    private CommandOutcome ApplyMergeTiledFill(ICommandContext ctx, Sheet sheet, IReadOnlyList<GridRange> overlappingMerges, (uint RowSpan, uint ColSpan) tileSpan)
    {
        var tileRows = (int)(_range.RowCount / tileSpan.RowSpan);
        var tileCols = (int)(_range.ColCount / tileSpan.ColSpan);
        var tilesByPosition = overlappingMerges.ToDictionary(merge => (
            (int)((merge.Start.Row - _range.Start.Row) / tileSpan.RowSpan),
            (int)((merge.Start.Col - _range.Start.Col) / tileSpan.ColSpan)));

        var sourceForTargetAnchor = new Dictionary<CellAddress, CellAddress>();
        for (var tr = 0; tr < tileRows; tr++)
        {
            for (var tc = 0; tc < tileCols; tc++)
            {
                var isSourceTile = _direction switch
                {
                    FillCellsDirection.Down => tr == 0,
                    FillCellsDirection.Up => tr == tileRows - 1,
                    FillCellsDirection.Right => tc == 0,
                    FillCellsDirection.Left => tc == tileCols - 1,
                    _ => false
                };
                if (isSourceTile)
                    continue;

                var sourceKey = _direction switch
                {
                    FillCellsDirection.Down => (0, tc),
                    FillCellsDirection.Up => (tileRows - 1, tc),
                    FillCellsDirection.Right => (tr, 0),
                    FillCellsDirection.Left => (tr, tileCols - 1),
                    _ => (tr, tc)
                };

                sourceForTargetAnchor[tilesByPosition[(tr, tc)].Start] = tilesByPosition[sourceKey].Start;
            }
        }

        var targetAnchors = sourceForTargetAnchor.Keys.ToList();
        if (targetAnchors.Count == 0)
            return new CommandOutcome(false, "The fill range must include at least one target cell.");
        if (targetAnchors.Any(address => !CommandGuards.CanEditCell(ctx.Workbook, sheet, address)))
            return CommandGuards.RejectSheetProtected();
        if (CommandGuards.RejectIfSplitsArray(sheet, targetAnchors, allowDynamicSpillMemberWrite: true) is { } splitsArrayRejection)
            return splitsArrayRejection;
        if (CommandGuards.RejectIfWritesIntoPivot(sheet, targetAnchors) is { } pivotRejection)
            return pivotRejection;

        _snapshot = [];
        _hyperlinkSnapshot = [];
        _richTextRunsSnapshot = [];
        _phoneticGuideSnapshot = [];
        var writtenCells = new List<CellAddress>(targetAnchors.Count);

        foreach (var target in targetAnchors)
        {
            var source = sourceForTargetAnchor[target];
            _snapshot.Add((target, sheet.GetCell(target)?.Clone(), sheet.GetStyleOnly(target.Row, target.Col)));
            _hyperlinkSnapshot.Add((
                target,
                sheet.Hyperlinks.TryGetValue(target, out var oldTarget),
                oldTarget,
                sheet.HyperlinkMetadata.TryGetValue(target, out var oldMetadata),
                oldMetadata));
            _richTextRunsSnapshot.Add((
                target,
                sheet.RichTextRuns.TryGetValue(target, out var oldRuns),
                oldRuns));
            _phoneticGuideSnapshot.Add((
                target,
                sheet.CellPhoneticGuides.TryGetValue(target, out var oldPhoneticGuide),
                oldPhoneticGuide));

            var sourceCell = sheet.GetCell(source);
            if (sourceCell is null)
            {
                sheet.ClearCell(target);
                if (sheet.GetStyleOnly(source.Row, source.Col) is { } sourceStyleOnly)
                    sheet.SetStyleOnly(target.Row, target.Col, sourceStyleOnly);
                else
                    sheet.ClearStyleOnly(target.Row, target.Col);
                sheet.Hyperlinks.Remove(target);
                sheet.HyperlinkMetadata.Remove(target);
                sheet.RichTextRuns.Remove(target);
                sheet.CellPhoneticGuides.Remove(target);
                writtenCells.Add(target);
                continue;
            }

            sheet.SetCell(target, CloneForTarget(sourceCell, source, target, sheet.Name));
            if (sheet.Hyperlinks.TryGetValue(source, out var sourceTarget))
                sheet.Hyperlinks[target] = sourceTarget;
            else
                sheet.Hyperlinks.Remove(target);

            if (sheet.HyperlinkMetadata.TryGetValue(source, out var sourceMetadata))
                sheet.HyperlinkMetadata[target] = sourceMetadata;
            else
                sheet.HyperlinkMetadata.Remove(target);

            if (sheet.RichTextRuns.TryGetValue(source, out var sourceRuns))
                sheet.RichTextRuns[target] = sourceRuns;
            else
                sheet.RichTextRuns.Remove(target);

            if (sheet.CellPhoneticGuides.TryGetValue(source, out var sourcePhoneticGuide))
                sheet.CellPhoneticGuides[target] = sourcePhoneticGuide;
            else
                sheet.CellPhoneticGuides.Remove(target);

            writtenCells.Add(target);
        }

        // r237: complete because it walks EVERY snapshot this command keeps. That is not a
        // coincidence of care -- the undo snapshots ARE, by construction, the full record of
        // what the command writes, so undo-completeness and no-op-completeness are the same
        // list. R237_NoOpDecisionUsesEverySnapshotContractTests holds that invariant: add a
        // sixth snapshot field without extending NothingChanged and the build stays green but
        // the contract fails.
        if (NothingChanged(sheet))
            return new CommandOutcome(true, IsNoOp: true);

        return new CommandOutcome(true, AffectedCells: writtenCells);
    }

    private static Cell CloneForTarget(Cell sourceCell, CellAddress source, CellAddress target, string sheetName)
    {
        var result = sourceCell.Clone();
        if (sourceCell.HasFormula && sourceCell.FormulaText is { } formula)
        {
            var rowOffset = (int)target.Row - (int)source.Row;
            var colOffset = (int)target.Col - (int)source.Col;
            RowColumnShiftHelpers.SetFormulaTextPreservingArrayIdentity(
                result,
                FormulaRewriter.Rewrite(formula, new PasteOffsetOp(rowOffset, colOffset), sheetName) ?? formula);
        }

        return result;
    }

    /// <summary>
    /// r237: whether this command's writes left the sheet as it found it. Every snapshot field the
    /// command keeps for undo is consulted, because those snapshots are exactly the set of things it
    /// writes -- a comparison that skipped one would report "nothing changed" for a fill that
    /// altered only, say, a hyperlink.
    /// </summary>
    private bool IsVertical => _direction is FillCellsDirection.Down or FillCellsDirection.Up;

    private bool IsInsideSourceEdge(GridRange merge) =>
        _range.Contains(merge) && _direction switch
        {
            FillCellsDirection.Down => merge.Start.Row == _range.Start.Row && merge.End.Row == _range.Start.Row,
            FillCellsDirection.Up => merge.Start.Row == _range.End.Row && merge.End.Row == _range.End.Row,
            FillCellsDirection.Right => merge.Start.Col == _range.Start.Col && merge.End.Col == _range.Start.Col,
            FillCellsDirection.Left => merge.Start.Col == _range.End.Col && merge.End.Col == _range.End.Col,
            _ => false
        };

    private bool NothingChanged(Sheet sheet) =>
        (_addedMerges is null || _addedMerges.Count == 0) &&
        CellWriteSnapshots.NothingChanged(
            sheet,
            _snapshot,
            _hyperlinkSnapshot,
            _richTextRunsSnapshot,
            _phoneticGuideSnapshot,
            comments: null) &&
        (_validationSnapshot is null || DataValidationListSnapshot.Unchanged(_validationSnapshot, sheet.DataValidations));
}
