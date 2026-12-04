using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Merges a rectangular range into a single cell region.</summary>
public sealed class MergeCellsCommand : IWorkbookCommand, IAffectedCellsCommand, IEstimatesMemory
{
    // R125-commands-undo-byte-budget: _snapshot below captures every non-top-left cell that gets
    // blanked by the merge (Cell clone, no style), so a merge over a large range should count
    // proportionally, not the flat 200-byte default. Matches PasteCellsCommand's constant for the
    // same (Address, Cell?) shape.
    private const int BytesPerCell = 300;

    private readonly SheetId _sheetId;
    private readonly GridRange _range;
    private List<(CellAddress Address, Cell? OldCell)>? _snapshot;
    private List<GridRange>? _absorbedRegions;
    private IReadOnlyList<CellAddress> _affectedCells = [];

    // R158-merge-comment-orphan: legacy Comments/CommentAuthors/ShownComments and ThreadedComments
    // are address-keyed dictionaries independent of Cell, so blanking a non-anchor cell's Cell value
    // (further below) does nothing to any comment that lives at that same address. Every other
    // comment-aware code path (GridView.Rendering's indicator pass, GridView.CommentPreview's hit
    // testing, CommentNavigationPlanner's Next Note/Comment) assumes a merged range's comments only
    // ever live at the anchor address -- see the invariant documented at
    // GridView.CommentPreview.cs's TryGetCommentPreviewForCell ("Comments/notes are only ever keyed
    // on a merged range's anchor cell"). Left alone, a comment surviving at a covered address becomes
    // both mis-rendered and permanently unreachable through every comment UI. These snapshots capture
    // the pre-merge state of all four collections across the whole range so Apply can relocate a
    // covered cell's comment to the anchor (first-covered-cell-wins if more than one covered cell
    // carries one, mirroring the "upper-left value survives" rule already applied to cell values
    // below) and Revert can put everything back exactly where it started.
    private Dictionary<CellAddress, string>? _commentSnapshot;
    private Dictionary<CellAddress, string>? _commentAuthorSnapshot;
    private HashSet<CellAddress>? _shownCommentSnapshot;
    private Dictionary<CellAddress, ThreadedComment>? _threadedCommentSnapshot;

    public string Label => "Merge Cells";

    public int EstimatedBytes => (int)Math.Min((long)(_snapshot?.Count ?? _range.CellCount) * BytesPerCell, int.MaxValue);

    // R116: every non-top-left cell in _range that Apply actually blanked (ClearCell/SetCell
    // below) must be surfaced here -- without it, WorkbookCellEditService.UpdateFormulaDependencies
    // never re-registers/clears the swallowed cell's own dependency edges, and RecalcEngine.
    // Recalculate short-circuits to an EmptyReport when there is nothing else dirty, leaving any
    // formula elsewhere that referenced the discarded value showing its stale pre-merge result
    // indefinitely. Mirrors the same fix already applied to ResizeStructuredTableCommand.
    public IReadOnlyList<CellAddress> AffectedCells => _affectedCells;

    public MergeCellsCommand(SheetId sheetId, GridRange range)
    {
        _sheetId = sheetId;
        _range   = range;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        _affectedCells = [];

        // Guard the same worksheet ceiling CopyRangeCommand/MoveRangeCommand already enforce for
        // their own destination ranges. Every caller of this command derives _range from a
        // UI selection (already bounded) EXCEPT FormatPainterCommandFactory's merge-tiling path,
        // which rounds a target range's row/column counts UP to a whole multiple of the source
        // merge's own span (ExpandTargetToMergeMultiple) -- a target anchored close enough to the
        // sheet edge can round past CellAddress.MaxRow/MaxCol with no clamp of its own. Rejecting
        // here (the single choke point every merge-creating command ultimately funnels through)
        // stops that out-of-bounds region from ever reaching sheet.AddMergedRegion, instead of
        // requiring every caller to remember its own bounds check.
        if (!WorksheetBounds.IsValidAddress(_range.Start) || !WorksheetBounds.IsValidAddress(_range.End))
            return new CommandOutcome(false, "Merge range is outside the worksheet bounds.");

        // r164 remediation, dense whole-sheet enumeration: five separate loops below walk
        // _range.AllCells(), and unlike Clear Contents the work here is genuinely per destination
        // cell -- every covered cell's value is blanked and its pre-merge StyleId recorded so a
        // later Unmerge can restore it -- so there is no populated-cells shortcut. Ctrl+A followed
        // by Merge & Center therefore asked for 17,179,869,184 iterations on the synchronous UI
        // thread. Cap it the way the tiled paste/fill paths are capped.
        if (_range.CellCount > PasteCommandFactory.MaxTiledPasteCellCount)
        {
            return new CommandOutcome(
                false,
                $"Merge range is too large ({_range.RowCount:N0} x {_range.ColCount:N0} = {_range.CellCount:N0} cells; the limit is {PasteCommandFactory.MaxTiledPasteCellCount:N0}). Select a smaller range and merge again.");
        }

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtected(sheet) is { } protectedOutcome)
            return protectedOutcome;

        // Excel refuses outright to merge a selection that touches ANY cell of a live dynamic-array
        // spill (or a legacy CSE / cached-array range loaded from a file) -- there is no exception for
        // selecting the array's exact full extent, unlike CommandGuards.RejectIfSplitsArray's "the
        // whole array may be replaced as a unit" rule for editing/clearing commands. That exception
        // does not apply here: a merge never removes the anchor's formula, it only blanks the other
        // covered cells and adds a merged region -- so even a merge whose footprint matches the spill's
        // full extent leaves the anchor cell itself part of a merged region afterwards, and
        // Sheet.IsSpillBlocked refuses to re-spill into (or through) a merged region on the very next
        // recalculation, silently turning the array into #SPILL!. This is the single choke point every
        // merge-creating command funnels through (see the worksheet-bounds comment above), so checking
        // here -- rather than relying on CellMergePlanner.HasLiveSpillTarget, which only the
        // ribbon-driven Merge & Center / Merge Cells / Merge Across paths call before ever constructing
        // this command -- also protects FormatPainterCommandFactory.AddTiledMerges' tiled-merge path,
        // which constructs MergeCellsCommand directly with no upstream guard of its own.
        if (sheet.HasArrayOrSpillMembers)
        {
            foreach (var addr in _range.AllCells())
            {
                if (sheet.TryGetArrayExtent(addr, out _, out _, out _))
                    return new CommandOutcome(false, "Can't merge cells that overlap a dynamic array's spill range.");
            }
        }

        // Real Excel allows merging a range that fully CONTAINS one or more smaller existing merged
        // regions: the smaller region(s) are silently absorbed (un-merged) and replaced by the single
        // new merge over the full selection. Only a genuinely PARTIAL overlap -- the new range
        // straddles an existing region's boundary without fully containing it -- is a real conflict
        // and still gets rejected, matching Excel's "That would remove merged cells..." refusal.
        var absorbed = new List<GridRange>();
        foreach (var existing in sheet.MergedRegions)
        {
            if (!Overlaps(_range, existing))
                continue;

            if (_range.Contains(existing))
            {
                absorbed.Add(existing);
                continue;
            }

            return new CommandOutcome(false, "Range overlaps an existing merged region.");
        }

        foreach (var table in sheet.StructuredTables)
        {
            if (Overlaps(_range, table.Range))
                return new CommandOutcome(false, "Cannot merge cells that overlap a table.");
        }

        _snapshot = [];
        _commentSnapshot = [];
        _commentAuthorSnapshot = [];
        _shownCommentSnapshot = [];
        _threadedCommentSnapshot = [];
        foreach (var addr in _range.AllCells())
        {
            _snapshot.Add((addr, sheet.GetCell(addr)?.Clone()));
            if (sheet.Comments.TryGetValue(addr, out var existingComment))
                _commentSnapshot[addr] = existingComment;
            if (sheet.CommentAuthors.TryGetValue(addr, out var existingAuthor))
                _commentAuthorSnapshot[addr] = existingAuthor;
            if (sheet.ShownComments.Contains(addr))
                _shownCommentSnapshot.Add(addr);
            if (sheet.ThreadedComments.TryGetValue(addr, out var existingThreaded))
                _threadedCommentSnapshot[addr] = existingThreaded;
        }

        foreach (var region in absorbed)
            sheet.RemoveMergedRegion(region);
        _absorbedRegions = absorbed;

        // Real Excel discards only the VALUE of every non-top-left cell (with the standard
        // content-loss warning) but keeps that cell's own formatting (fill/font/number-format/
        // borders) alive -- an Unmerge later brings back an empty cell that still carries its
        // original look, matching Excel. sheet.ClearCell would hard-delete the whole Cell record
        // (value AND StyleId together), permanently losing the formatting. Only cells that actually
        // carry non-default formatting need to survive as a blank-but-styled Cell (mirroring the
        // preserved-style blanking pattern ClearContentsCommand.Apply already uses); a plain,
        // unstyled value cell has nothing to preserve, so it is still fully removed as before.
        var topLeft = _range.Start;

        // Relocate (or, if the anchor is already occupied, discard) any comment/note left behind on
        // a covered cell -- see the field comments on the snapshot dictionaries above for why this
        // must happen. "First covered cell wins" the anchor slot when more than one covered cell has
        // a comment of the same kind, matching the value-loss rule Excel itself applies when merging
        // a selection with data in more than one cell.
        var anchorHasLegacyComment = _commentSnapshot.ContainsKey(topLeft);
        var anchorHasThreadedComment = _threadedCommentSnapshot.ContainsKey(topLeft);
        var legacyCommentMigrated = false;
        var threadedCommentMigrated = false;
        foreach (var addr in _range.AllCells())
        {
            if (addr == topLeft) continue;

            if (_commentSnapshot.TryGetValue(addr, out var coveredComment))
            {
                if (!anchorHasLegacyComment && !legacyCommentMigrated)
                {
                    sheet.Comments[topLeft] = coveredComment;
                    if (_commentAuthorSnapshot.TryGetValue(addr, out var coveredAuthor))
                        sheet.CommentAuthors[topLeft] = coveredAuthor;
                    if (_shownCommentSnapshot.Contains(addr))
                        sheet.ShownComments.Add(topLeft);
                    legacyCommentMigrated = true;
                }

                sheet.Comments.Remove(addr);
                sheet.CommentAuthors.Remove(addr);
                sheet.ShownComments.Remove(addr);
            }

            if (_threadedCommentSnapshot.TryGetValue(addr, out var coveredThreaded))
            {
                if (!anchorHasThreadedComment && !threadedCommentMigrated)
                {
                    sheet.ThreadedComments[topLeft] = coveredThreaded;
                    threadedCommentMigrated = true;
                }

                sheet.ThreadedComments.Remove(addr);
            }
        }

        // Excel formats the whole merged area from its top-left cell (probed through COM): every
        // covered cell takes the anchor's fill, font, alignment and number format, so after an
        // Unmerge all the cells carry the anchor's look and whatever the covered cells looked like
        // before is gone. Only the outer border edges stay as each cell had them; interior edges
        // disappear with the merge.
        var anchorCell = sheet.GetCell(topLeft);
        var anchorStyleId = anchorCell?.StyleId ?? sheet.GetStyleOnly(topLeft.Row, topLeft.Col) ?? StyleId.Default;
        var anchorStyle = ctx.Workbook.GetStyle(anchorStyleId);

        var affected = new List<CellAddress>();
        foreach (var addr in _range.AllCells())
        {
            var oldCell = sheet.GetCell(addr);
            var oldStyleId = oldCell?.StyleId ?? sheet.GetStyleOnly(addr.Row, addr.Col) ?? StyleId.Default;
            var newStyleId = MergedCellStyleId(ctx.Workbook, anchorStyle, ctx.Workbook.GetStyle(oldStyleId), addr);

            if (addr == topLeft)
            {
                if (anchorCell is not null && newStyleId != anchorCell.StyleId)
                    anchorCell.StyleId = newStyleId;
                continue;
            }

            if (oldCell is null || (oldCell.StyleId == StyleId.Default && newStyleId == StyleId.Default))
            {
                sheet.ClearCell(addr);
                if (oldCell is not null)
                    affected.Add(addr);
                if (oldCell is null && newStyleId != StyleId.Default)
                {
                    var styled = Cell.FromValue(BlankValue.Instance);
                    styled.StyleId = newStyleId;
                    sheet.SetCell(addr, styled);
                    affected.Add(addr);
                }
                continue;
            }

            var cleared = Cell.FromValue(BlankValue.Instance);
            cleared.StyleId = newStyleId;
            sheet.SetCell(addr, cleared);
            affected.Add(addr);
        }
        _affectedCells = affected;

        sheet.AddMergedRegion(_range);
        return new CommandOutcome(true, AffectedCells: affected, IsNoOp: NothingChanged(sheet));
    }

    private StyleId MergedCellStyleId(Workbook workbook, CellStyle anchorStyle, CellStyle ownStyle, CellAddress address)
    {
        var merged = anchorStyle.Clone();
        var none = new CellBorder(BorderStyle.None);
        var firstRow = address.Row == _range.Start.Row;
        var lastRow = address.Row == _range.End.Row;
        var firstCol = address.Col == _range.Start.Col;
        var lastCol = address.Col == _range.End.Col;
        merged.BorderTop = firstRow ? ownStyle.BorderTop : none;
        merged.BorderBottom = lastRow ? ownStyle.BorderBottom : none;
        merged.BorderLeft = firstCol ? ownStyle.BorderLeft : none;
        merged.BorderRight = lastCol ? ownStyle.BorderRight : none;
        merged.BorderDiagonalDown = none;
        merged.BorderDiagonalUp = none;
        return workbook.RegisterStyle(merged);
    }

    /// <summary>
    /// r261: merging a range that is already merged exactly that way absorbs the existing region and
    /// re-adds it, blanks cells that are already blank, and puts each comment back where it was.
    /// r232 recorded that the net effect is nil but "establishing that means reasoning through five
    /// loops rather than adding a guard". The post-hoc form does not reason through them: it compares
    /// the record of what they did.
    ///
    /// <para>Revert restores six things -- the merged region and the absorbed ones, the covered
    /// cells, and the four per-address comment collections -- and all six are compared here. The
    /// comment half matters on its own: Apply MIGRATES a covered cell's comment onto the anchor, so a
    /// merge that moved a note changed something even when every cell value already matched.</para>
    /// </summary>
    private bool NothingChanged(Sheet sheet)
    {
        if (_snapshot is null)
            return false;

        if (!MergedRegionsUnchanged(sheet, _absorbedRegions))
            return false;

        foreach (var (address, oldCell) in _snapshot)
        {
            if (!CellEditCompanionSnapshot.SameCellOrAbsent(sheet, address, oldCell))
                return false;
        }

        return CommentsUnchanged(
            sheet, _commentSnapshot, _commentAuthorSnapshot, _shownCommentSnapshot, _threadedCommentSnapshot);
    }

    /// <summary>
    /// The merge this command adds is a change unless the sheet already carried exactly it: the
    /// regions overlapping the range afterwards must be the same set Apply absorbed.
    /// </summary>
    private bool MergedRegionsUnchanged(Sheet sheet, List<GridRange>? absorbedRegions)
    {
        var captured = absorbedRegions ?? [];
        var current = sheet.MergedRegions.Where(region => region.Overlaps(_range)).ToList();
        if (current.Count != captured.Count)
            return false;

        foreach (var region in captured)
        {
            if (!current.Contains(region))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Each of the four collections, per address across the merged range -- the same addresses Revert
    /// walks, so the comparison covers exactly what the restore covers.
    /// </summary>
    private bool CommentsUnchanged(
        Sheet sheet,
        Dictionary<CellAddress, string>? comments,
        Dictionary<CellAddress, string>? authors,
        HashSet<CellAddress>? shown,
        Dictionary<CellAddress, ThreadedComment>? threaded)
    {
        foreach (var address in _range.AllCells())
        {
            if (!SameEntry(sheet.Comments, comments, address, string.Equals))
                return false;
            if (!SameEntry(sheet.CommentAuthors, authors, address, string.Equals))
                return false;
            if (sheet.ShownComments.Contains(address) != (shown?.Contains(address) ?? false))
                return false;
            if (!SameEntry(sheet.ThreadedComments, threaded, address, ReferenceEquals))
                return false;
        }

        return true;
    }

    private static bool SameEntry<T>(
        IDictionary<CellAddress, T> current,
        Dictionary<CellAddress, T>? captured,
        CellAddress address,
        Func<T?, T?, bool> same)
    {
        var presentNow = current.TryGetValue(address, out var now);
        T? before = default;
        var presentBefore = captured is not null && captured.TryGetValue(address, out before);

        return presentNow == presentBefore && (!presentNow || same(now, before));
    }

    public void Revert(ICommandContext ctx)
    {
        if (_snapshot is null) return;
        var sheet = ctx.GetSheet(_sheetId);

        sheet.RemoveMergedRegion(_range);

        if (_absorbedRegions is not null)
        {
            foreach (var region in _absorbedRegions)
                sheet.AddMergedRegion(region);
        }

        foreach (var (addr, oldCell) in _snapshot)
        {
            if (oldCell is null)
                sheet.ClearCell(addr);
            else
                sheet.SetCell(addr, oldCell.Clone());
        }

        // Undo the comment/note relocation performed in Apply -- put every one of the four
        // collections back to exactly its pre-merge, per-address state (including putting a
        // migrated comment back on its original covered cell and clearing it back off the anchor).
        foreach (var addr in _range.AllCells())
        {
            sheet.Comments.Remove(addr);
            if (_commentSnapshot is not null && _commentSnapshot.TryGetValue(addr, out var comment))
                sheet.Comments[addr] = comment;

            sheet.CommentAuthors.Remove(addr);
            if (_commentAuthorSnapshot is not null && _commentAuthorSnapshot.TryGetValue(addr, out var author))
                sheet.CommentAuthors[addr] = author;

            sheet.ShownComments.Remove(addr);
            if (_shownCommentSnapshot is not null && _shownCommentSnapshot.Contains(addr))
                sheet.ShownComments.Add(addr);

            sheet.ThreadedComments.Remove(addr);
            if (_threadedCommentSnapshot is not null && _threadedCommentSnapshot.TryGetValue(addr, out var threaded))
                sheet.ThreadedComments[addr] = threaded;
        }
    }

    private static bool Overlaps(GridRange a, GridRange b) =>
        a.Start.Row <= b.End.Row && a.End.Row >= b.Start.Row &&
        a.Start.Col <= b.End.Col && a.End.Col >= b.Start.Col;
}

/// <summary>Removes a merged cell region (makes cells independent again).</summary>
public sealed class UnmergeCellsCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly GridRange _range;
    private bool _removed;
    private List<(CellAddress Address, Cell? OldCell)>? _restyled;

    public string Label => "Unmerge Cells";

    public UnmergeCellsCommand(SheetId sheetId, GridRange range)
    {
        _sheetId = sheetId;
        _range   = range;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtected(sheet) is { } protectedOutcome)
            return protectedOutcome;

        // R116: matches CellMergePlanner's NoOpWorkbookCommand convention -- unmerging a range that
        // was never actually merged must report IsNoOp so CommandBus skips pushing an undo entry,
        // rather than leaving a phantom "Unmerge Cells" entry that Revert then correctly no-ops on
        // anyway. Today's production callers (CellMergePlanner.CreateUnmergeCommands and the Merge
        // & Center / Merge Cells toggle-to-unmerge branches) already pre-filter to real merged
        // regions, but this command is public and must not rely on that caller discipline.
        _removed = sheet.RemoveMergedRegion(_range);
        _restyled = null;
        if (_removed)
            PropagateAnchorFormatting(sheet, ctx.Workbook);

        return new CommandOutcome(true, IsNoOp: !_removed);
    }

    /// <summary>
    /// Excel gives every cell of an unmerged area the formatting of the merged cell (probed through
    /// COM), so a fill, font or alignment applied while the cells were merged reaches all of them.
    /// Each cell keeps its own borders.
    /// </summary>
    private void PropagateAnchorFormatting(Sheet sheet, Workbook workbook)
    {
        if (_range.CellCount <= 1 || _range.CellCount > PasteCommandFactory.MaxTiledPasteCellCount)
            return;

        var anchor = _range.Start;
        var anchorStyle = workbook.GetStyle(
            sheet.GetCell(anchor)?.StyleId ?? sheet.GetStyleOnly(anchor.Row, anchor.Col) ?? StyleId.Default);

        foreach (var address in _range.AllCells())
        {
            if (address == anchor)
                continue;

            var cell = sheet.GetCell(address);
            var ownId = cell?.StyleId ?? sheet.GetStyleOnly(address.Row, address.Col) ?? StyleId.Default;
            var own = workbook.GetStyle(ownId);
            var restyled = anchorStyle.Clone();
            restyled.BorderTop = own.BorderTop;
            restyled.BorderBottom = own.BorderBottom;
            restyled.BorderLeft = own.BorderLeft;
            restyled.BorderRight = own.BorderRight;
            restyled.BorderDiagonalDown = own.BorderDiagonalDown;
            restyled.BorderDiagonalUp = own.BorderDiagonalUp;
            var newId = workbook.RegisterStyle(restyled);
            if (newId == ownId)
                continue;

            (_restyled ??= []).Add((address, cell?.Clone()));
            if (cell is not null)
            {
                cell.StyleId = newId;
            }
            else
            {
                var styled = Cell.FromValue(BlankValue.Instance);
                styled.StyleId = newId;
                sheet.SetCell(address, styled);
            }
        }
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_removed)
            return;

        var sheet = ctx.GetSheet(_sheetId);
        if (_restyled is not null)
        {
            foreach (var (address, oldCell) in _restyled)
            {
                if (oldCell is null)
                    sheet.ClearCell(address);
                else
                    sheet.SetCell(address, oldCell.Clone());
            }

            _restyled = null;
        }

        if (!sheet.MergedRegions.Contains(_range))
            sheet.AddMergedRegion(_range);
        _removed = false;
    }
}
