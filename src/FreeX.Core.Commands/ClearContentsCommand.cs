using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed class ClearContentsCommand : IWorkbookCommand, IEstimatesMemory
{
    // R120-commands-undo-byte-budget-2: the undo snapshot holds a Cell clone plus style (plus
    // companion hyperlink/rich-text/phonetic-guide dictionary entries) for every occupied cell in
    // _range, scaling with _range.CellCount, not a flat per-command constant. Without this,
    // CommandBus's 50 MB undo byte-budget bills every Clear Contents at the 200-byte
    // IEstimatesMemory default regardless of size, so clearing a huge range never trips the budget
    // and only the 100-entry depth cap bounds the undo stack.
    private const int BytesPerCell = 300;

    private readonly SheetId _sheetId;
    private readonly GridRange _range;
    // R38-commands-cut-move-2-3: true only when this ClearContentsCommand is the tail end of a
    // CUT (move) -- e.g. the cross-sheet Cut+Paste fallback in WorkbookSession clears the source
    // range after the destination has already been populated. A plain user-invoked "Clear
    // Contents" (Delete key / ribbon Clear > Clear Contents) on a merged cell leaves the merge in
    // place in real Excel (only the value clears), so merges must NOT be torn down for that case
    // -- only a genuine Cut needs the source's merge removed, matching Excel's "cut unmerges the
    // vacated source, paste re-merges at the destination" move semantics.
    private readonly bool _isCutSource;
    private readonly bool _removeStoredCells;
    private List<(CellAddress Address, Cell? OldCell, StyleId? OldStyleOnly)>? _snapshot;
    private TableHeaderRenameTransaction? _headerRename;
    private Dictionary<CellAddress, string>? _hyperlinkSnapshot;
    private Dictionary<CellAddress, HyperlinkMetadata>? _hyperlinkMetadataSnapshot;
    private Dictionary<CellAddress, IReadOnlyList<CellTextRun>>? _richTextRunsSnapshot;
    private Dictionary<CellAddress, CellPhoneticGuide>? _phoneticGuideSnapshot;
    private List<GridRange>? _mergedRegionsSnapshot;
    private List<(int Index, PivotTableModel PivotTable)>? _removedPivotTables;

    public string Label => "Clear Contents";

    /// <inheritdoc/>
    public int EstimatedBytes => (int)Math.Min(_range.CellCount * BytesPerCell + (_headerRename?.EstimatedBytes ?? 0), int.MaxValue);

    public ClearContentsCommand(SheetId sheetId, GridRange range, bool isCutSource = false, bool removeStoredCells = false)
    {
        _sheetId = sheetId;
        _range = range;
        _isCutSource = isCutSource;
        _removeStoredCells = removeStoredCells;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);

        // Array entry needs the entire selection checked even when it contains only spill
        // members. Those members may lie outside the populated cell bounds.
        if (_removeStoredCells)
        {
            if (sheet.IsProtected)
                foreach (var address in _range.AllCells())
                    if (!CommandGuards.CanEditCell(ctx.Workbook, sheet, address))
                        return CommandGuards.RejectSheetProtected();
            if (CommandGuards.RejectIfSplitsArray(sheet, _range.AllCells(), allowDynamicSpillMemberWrite: true) is { } rejection)
                return rejection;
        }

        // Excel clears a pivot report only as a whole, and clearing all of it removes the pivot.
        if (CommandGuards.RejectIfClearsPartOfPivot(sheet, _range) is { } pivotRejection)
            return pivotRejection;
        _removedPivotTables = null;

        // r164 remediation, dense whole-sheet enumeration: every loop below walked _range.AllCells(),
        // so Ctrl+A followed by the Delete key asked for 17,179,869,184 iterations on the
        // synchronous UI thread and never came back. Clearing only ever touches cells that hold
        // something, so narrow the range to the part that can (see SheetRangeScope) instead of
        // capping the selection -- a cap would reject select-all Delete outright, and today a
        // whole-column Clear Contents completes in ~100 ms.
        var scope = SheetRangeScope.ClampToPopulated(sheet, _range);
        if (scope is null)
        {
            // r220: this early return was already correct about there being nothing to clear -- a
            // null scope means no populated cell intersects the selection -- it just never said so,
            // and pressing Delete over empty cells is about as ordinary as gestures get. Saying it
            // keeps the undo entry off the stack, and so keeps the user's pending redo alive.
            _snapshot = [];
            return new CommandOutcome(true, AffectedCells: [], IsNoOp: true);
        }

        var effectiveRange = scope.Value;
        if (sheet.IsProtected)
        {
            foreach (var address in effectiveRange.AllCells())
            {
                if (!CommandGuards.CanEditCell(ctx.Workbook, sheet, address))
                    return CommandGuards.RejectSheetProtected();
            }
        }

        // R25-spill-dynamic-deep-3 / R112-array-anchor-edit: clearing ONLY a live dynamic-array
        // spill's anchor cell is legitimate -- Excel lets a spilling formula be deleted from its
        // anchor alone, which removes the formula and its entire spill along with it. That
        // anchor-alone carve-out (and its narrower legacy-CSE exclusion) now lives centrally in
        // CommandGuards.RejectIfSplitsArray, so the full range can be passed through unfiltered here.
        if (!_removeStoredCells && CommandGuards.RejectIfSplitsArray(sheet, effectiveRange.AllCells(), allowDynamicSpillMemberWrite: true) is { } splitsArrayRejection)
            return splitsArrayRejection;

        _headerRename = TableHeaderRenameTransaction.CaptureRange(ctx, sheet, effectiveRange);
        if (_isCutSource && _headerRename.HasCandidates)
            return new CommandOutcome(false, "This cut operation cannot safely move table headers with the selected paste options.");
        _snapshot = [];
        _hyperlinkSnapshot = sheet.Hyperlinks
            .Where(pair => _range.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        _hyperlinkMetadataSnapshot = sheet.HyperlinkMetadata
            .Where(pair => _range.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        _richTextRunsSnapshot = sheet.RichTextRuns
            .Where(pair => _range.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        _phoneticGuideSnapshot = sheet.CellPhoneticGuides
            .Where(pair => _range.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        if (_isCutSource)
        {
            // A merge fully contained in the cut range moved with the cut selection (it was
            // already recreated at the destination by the paste half of the composite command),
            // so remove it here at the source -- otherwise Sheet1 keeps rendering a merged (now
            // blank) block that real Excel would have unmerged.
            List<GridRange>? retainedMerges = null;
            var mergedRegions = sheet.MergedRegions;
            for (var index = 0; index < mergedRegions.Count; index++)
            {
                var mergedRegion = mergedRegions[index];
                if (_range.Contains(mergedRegion))
                {
                    if (retainedMerges is null)
                    {
                        _mergedRegionsSnapshot = mergedRegions.ToList();
                        retainedMerges = new List<GridRange>(mergedRegions.Count - 1);
                        for (var retainedIndex = 0; retainedIndex < index; retainedIndex++)
                            retainedMerges.Add(mergedRegions[retainedIndex]);
                    }

                    continue;
                }

                retainedMerges?.Add(mergedRegion);
            }

            if (retainedMerges is not null)
                sheet.ReplaceMergedRegions(retainedMerges);
        }

        var affected = new List<CellAddress>();
        foreach (var address in effectiveRange.AllCells())
        {
            var oldCell = sheet.GetCell(address)?.Clone();
            var oldStyleOnly = sheet.GetStyleOnly(address.Row, address.Col);
            var hasHyperlink = sheet.Hyperlinks.ContainsKey(address);
            var hasHyperlinkMetadata = sheet.HyperlinkMetadata.ContainsKey(address);
            var hasRichTextRuns = sheet.RichTextRuns.ContainsKey(address);
            var hasPhoneticGuide = sheet.CellPhoneticGuides.ContainsKey(address);
            if (oldCell is null &&
                !oldStyleOnly.HasValue &&
                !hasHyperlink &&
                !hasHyperlinkMetadata &&
                !hasRichTextRuns &&
                !hasPhoneticGuide)
            {
                continue;
            }

            _snapshot.Add((address, oldCell, oldStyleOnly));

            var cleared = Cell.FromValue(BlankValue.Instance);
            if (oldCell is not null)
                cleared.StyleId = oldCell.StyleId;
            else if (oldStyleOnly.HasValue)
                cleared.StyleId = oldStyleOnly.Value;
            // A formatted spill member has no stored content to clear. Creating a blank
            // cell here would mask the owning formula's spill value even after recalculation.
            // Keep its style-only entry and clear any content companions below as usual.
            var isSpillMember = oldCell is null &&
                sheet.TryGetArrayExtent(address, out var spillAnchor, out _, out _) &&
                !address.Equals(spillAnchor);
            if (_removeStoredCells)
            {
                sheet.ClearCell(address);
                if (oldCell is not null && oldCell.StyleId != StyleId.Default)
                    sheet.SetStyleOnly(address.Row, address.Col, oldCell.StyleId);
            }
            else if (!isSpillMember)
                sheet.SetCell(address, cleared);
            // Excel (verified via COM and the saved <hyperlinks> part): Clear Contents / the Delete key
            // removes the cell's hyperlink together with its value, but the Hyperlink cell style it
            // applied stays on the now-blank cell (only Clear All also resets the style).
            sheet.Hyperlinks.Remove(address);
            sheet.HyperlinkMetadata.Remove(address);
            sheet.RichTextRuns.Remove(address);
            // R78-selfreg-twin-sweep-4: a phonetic guide (furigana) belongs to the content being
            // cleared -- like RichTextRuns above, it must not survive the clear or a later
            // run-formatting-only edit on brand-new content typed into this cell would re-emit the
            // OLD guide's <rPh> offsets against textually-unrelated text (see SourcePackageSnapshot
            // patch computation).
            sheet.CellPhoneticGuides.Remove(address);
            affected.Add(address);
        }

        RemoveClearedPivotTables(sheet);
        try { _headerRename?.Apply(ctx); }
        catch (InvalidOperationException ex) { Revert(ctx); return new CommandOutcome(false, ex.Message); }
        if (_headerRename is not null) affected.AddRange(_headerRename.Affected);
        return new CommandOutcome(true, AffectedCells: affected);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_snapshot is null)
            return;

        _headerRename?.Revert();
        var sheet = ctx.GetSheet(_sheetId);
        if (_removedPivotTables is not null)
        {
            foreach (var (index, pivotTable) in _removedPivotTables)
                sheet.PivotTables.Insert(Math.Min(index, sheet.PivotTables.Count), pivotTable);
            _removedPivotTables = null;
        }
        if (_mergedRegionsSnapshot is not null)
            sheet.ReplaceMergedRegions(_mergedRegionsSnapshot);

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

        foreach (var (address, _, _) in _snapshot)
        {
            sheet.Hyperlinks.Remove(address);
            sheet.HyperlinkMetadata.Remove(address);
            sheet.RichTextRuns.Remove(address);
            sheet.CellPhoneticGuides.Remove(address);
        }
        if (_hyperlinkSnapshot is not null)
        {
            foreach (var (address, target) in _hyperlinkSnapshot)
                sheet.Hyperlinks[address] = target;
        }
        if (_hyperlinkMetadataSnapshot is not null)
        {
            foreach (var (address, metadata) in _hyperlinkMetadataSnapshot)
                sheet.HyperlinkMetadata[address] = metadata;
        }
        if (_richTextRunsSnapshot is not null)
        {
            foreach (var (address, runs) in _richTextRunsSnapshot)
                sheet.RichTextRuns[address] = runs;
        }
        if (_phoneticGuideSnapshot is not null)
        {
            foreach (var (address, guide) in _phoneticGuideSnapshot)
                sheet.CellPhoneticGuides[address] = guide;
        }
    }

    // A pivot whose whole report was cleared goes with it, as in Excel, along with the report's
    // formatting, which FreeX keeps on the cells while Excel draws it from the pivot style.
    private void RemoveClearedPivotTables(Sheet sheet)
    {
        for (var index = sheet.PivotTables.Count - 1; index >= 0; index--)
        {
            var pivotTable = sheet.PivotTables[index];
            var report = CommandGuards.PivotReportRange(pivotTable);
            if (!_range.Contains(report))
                continue;

            (_removedPivotTables ??= []).Insert(0, (index, pivotTable));
            sheet.PivotTables.RemoveAt(index);
            foreach (var (address, _, _) in _snapshot!)
            {
                if (!report.Contains(address))
                    continue;
                if (sheet.GetCell(address) is { } cell)
                    cell.StyleId = StyleId.Default;
                else
                    sheet.ClearStyleOnly(address.Row, address.Col);
            }
        }
    }

    private static void RestoreStyleOnly(Sheet sheet, CellAddress address, StyleId? styleId)
    {
        if (styleId.HasValue)
            sheet.SetStyleOnly(address.Row, address.Col, styleId.Value);
        else
            sheet.ClearStyleOnly(address.Row, address.Col);
    }
}
