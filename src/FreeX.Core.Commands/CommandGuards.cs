using System.Diagnostics.CodeAnalysis;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public static class CommandGuards
{
    private const string SheetProtectedMessage = "The sheet is protected.";
    private const string PivotTableNotFoundMessage = "PivotTable was not found.";
    private const string StructuredTableNotFoundMessage = "Table was not found.";
    internal const string MovesTableCellsMessage = "This won't work because it would move cells in a table on your worksheet.";
    internal const string ArrayFormulaInTableMessage = "Multi-cell array formulas aren't allowed in tables.";
    private const string StructuredTableHasNoColumnsMessage = "Table has no columns.";
    private const string SourceSheetNotFoundMessage = "Source sheet was not found.";
    private const string TargetSheetNotFoundMessage = "Target sheet was not found.";
    private const string PivotTableNameRequiredMessage = "PivotTable name is required.";
    private const string PivotTableTargetRangeOnTargetSheetMessage = "PivotTable target range must be on the target sheet.";
    private const string PivotTableSourceRangeRequiresHeadersMessage = "PivotTable source range must include headers and data.";
    private const string PivotTableFieldIndexOutsideSourceRangeMessage = "PivotTable field index is outside the source range.";
    private const string PivotTableRequiresDataFieldMessage = "PivotTable requires at least one data field.";
    private const string PivotChangeMessage =
        "We can't make this change for the selected cells because it will affect a PivotTable. " +
        "Use the field list to change the report. If you are trying to insert or delete cells, " +
        "move the PivotTable and try again.";
    private const string PivotPartMessage = "We can't change this part of the PivotTable.";
    private const string PivotSortCellMessage =
        "Select a label or value in the PivotTable to sort it.";
    private const string PivotRefreshWouldOverwriteDataMessage =
        "Cannot overwrite data. Existing data will be lost when you refresh the report. To refresh, move or delete the data next to the PivotTable, then refresh again.";
    private const string RowRangeOutsideWorksheetBoundsMessage = "Row range is outside the worksheet bounds.";
    private const string ColumnRangeOutsideWorksheetBoundsMessage = "Column range is outside the worksheet bounds.";
    private const string AllowedEditRangeOnTargetSheetMessage = "Allowed edit range must be on the target sheet.";
    private const string CouldNotInsertSubtotalRowMessage = "Could not insert subtotal row.";
    private const string CannotChangePartOfArrayMessage = "You cannot change part of an array.";
    private const string CannotChangePartOfDataTableMessage = "You cannot change part of a Data Table.";
    private const string TableOverlapsSpillMessage = "A table cannot overlap a spilled array range.";

    /// <summary>
    /// Excel refuses a whole-row/column insert or delete that cuts through a What-If Data Table
    /// result body ("Can't change part of a data table"). An insert is rejected when it lands on a
    /// body row/column; a delete is rejected when it overlaps the body without covering all of it.
    /// </summary>
    /// <summary>
    /// Excel won't delete sheet rows that take a table's header row unless they take the whole
    /// table: the first data row would otherwise become the header and its values the column names.
    /// </summary>
    internal static CommandOutcome? RejectIfDeletesTableHeaderRow(Sheet sheet, uint startRow, uint endRow)
    {
        foreach (var table in sheet.StructuredTables)
        {
            var headerRow = table.Range.Start.Row;
            var hasHeaderRow = table.HeaderRowCount is null or > 0;
            var takesWholeTable = startRow <= table.Range.Start.Row && endRow >= table.Range.End.Row;
            if (hasHeaderRow && headerRow >= startRow && headerRow <= endRow && !takesWholeTable)
                return new CommandOutcome(false, MovesTableCellsMessage);
        }

        return null;
    }

    internal static CommandOutcome RejectChangesPartOfDataTable() =>
        new(false, CannotChangePartOfDataTableMessage);

    /// <summary>Excel refuses a sort over any result cell of a What-If Data Table, even one that
    /// takes in the whole table.</summary>
    internal static CommandOutcome? RejectIfOverlapsDataTable(Sheet sheet, GridRange range) =>
        sheet.HasDataTableRanges && sheet.DataTableRegistrations.Any(table => range.Overlaps(table.BodyRange))
            ? RejectChangesPartOfDataTable()
            : null;

    internal static CommandOutcome? RejectIfStructuralEditSplitsDataTable(
        Sheet sheet, bool isRowAxis, uint start, uint end, bool isInsert)
    {
        if (!sheet.HasDataTableRanges)
            return null;

        foreach (var registration in sheet.DataTableRegistrations)
        {
            var body = registration.BodyRange;
            var bodyStart = isRowAxis ? body.Start.Row : body.Start.Col;
            var bodyEnd = isRowAxis ? body.End.Row : body.End.Col;
            var splits = isInsert
                ? start >= bodyStart && start <= bodyEnd
                : end >= bodyStart && start <= bodyEnd && !(start <= bodyStart && end >= bodyEnd);
            if (splits)
                return new CommandOutcome(false, CannotChangePartOfDataTableMessage);
        }

        return null;
    }

    public static CommandOutcome? RejectIfProtected(Sheet sheet)
    {
        return sheet.IsProtected
            ? new CommandOutcome(false, SheetProtectedMessage)
            : null;
    }

    public static CommandOutcome RejectSheetProtected() =>
        new(false, SheetProtectedMessage);

    public static CommandOutcome? RejectIfProtectedWithoutPermission(
        Sheet sheet,
        SheetProtectionPermission permission)
    {
        if (!sheet.IsProtected)
            return null;

        return sheet.ProtectionPermissions.Contains(permission)
            ? null
            : new CommandOutcome(false, SheetProtectedMessage);
    }

    /// <summary>
    /// Excel refuses to delete rows on a protected sheet when any cell of those rows is locked,
    /// including empty cells outside the used range, even with "Delete rows" allowed.
    /// </summary>
    public static CommandOutcome? RejectIfLockedCellsInRows(Workbook workbook, Sheet sheet, uint startRow, uint endRow)
    {
        if (!sheet.IsProtected)
            return null;

        return RejectIfLockedCellsInWholeAxis(workbook, sheet, startRow, endRow, isRow: true);
    }

    /// <summary>Column counterpart of <see cref="RejectIfLockedCellsInRows"/>.</summary>
    public static CommandOutcome? RejectIfLockedCellsInColumns(Workbook workbook, Sheet sheet, uint startCol, uint endCol)
    {
        if (!sheet.IsProtected)
            return null;

        return RejectIfLockedCellsInWholeAxis(workbook, sheet, startCol, endCol, isRow: false);
    }

    private static CommandOutcome? RejectIfLockedCellsInWholeAxis(
        Workbook workbook, Sheet sheet, uint start, uint end, bool isRow)
    {
        var defaults = isRow ? sheet.RowStyles : sheet.ColumnStyles;
        var otherStyles = isRow ? sheet.ColumnStyles : sheet.RowStyles;
        var otherLimit = isRow ? CellAddress.MaxCol : CellAddress.MaxRow;

        CellAddress Address(uint axis, uint other) => isRow
            ? new CellAddress(sheet.Id, axis, other)
            : new CellAddress(sheet.Id, other, axis);

        for (var axis = start; axis <= end; axis++)
        {
            // A whole-axis unlocked default covers empty cells beyond the used range.
            // Check overrides separately below rather than walking a million empty rows.
            if (defaults.TryGetValue(axis, out var styleId) && !workbook.GetStyle(styleId).Locked)
            {
                foreach (var other in otherStyles.Keys)
                    if (!CanEditCell(workbook, sheet, Address(axis, other)))
                        return RejectSheetProtected();
                continue;
            }

            // A bounded collection of cell overrides or allowed-edit ranges may cover the
            // entire axis even without an unlocked default. Stop at the first locked cell.
            for (uint other = 1; other <= otherLimit; other++)
                if (!CanEditCell(workbook, sheet, Address(axis, other)))
                    return RejectSheetProtected();
        }

        var range = new GridRange(Address(start, 1), Address(end, otherLimit));
        foreach (var (key, _) in sheet.GetStyleOnlyEntries(range))
            if (!CanEditCell(workbook, sheet, new CellAddress(sheet.Id, key.Row, key.Col)))
                return RejectSheetProtected();
        foreach (var (address, _) in sheet.EnumerateCells())
            if (range.Contains(address) && !CanEditCell(workbook, sheet, address))
                return RejectSheetProtected();

        return null;
    }

    public static CommandOutcome? RejectIfWorkbookStructureProtected(Workbook workbook)
    {
        return workbook.IsStructureProtected
            ? new CommandOutcome(false, "The workbook structure is protected.")
            : null;
    }

    public static CommandOutcome RejectPivotTableNotFound() =>
        new(false, PivotTableNotFoundMessage);

    public static bool TryFindPivotTable(
        Sheet sheet,
        string pivotTableName,
        [NotNullWhen(true)] out PivotTableModel? pivotTable)
    {
        foreach (var candidate in sheet.PivotTables)
        {
            if (string.Equals(candidate.Name, pivotTableName, StringComparison.OrdinalIgnoreCase))
            {
                pivotTable = candidate;
                return true;
            }
        }

        pivotTable = null;
        return false;
    }

    public static PivotCacheModel? FindPivotCache(Workbook workbook, PivotTableModel pivotTable)
    {
        foreach (var cache in workbook.PivotCaches)
            if (cache.CacheId == pivotTable.CacheId)
                return cache;

        return null;
    }

    /// <summary>
    /// R107-round2: shared "a structured table's name is about to be freed" guard for every command
    /// that removes a <see cref="StructuredTableModel"/> from a sheet's <c>StructuredTables</c>
    /// collection — Convert to Range, Delete Sheet, and a row/column delete that fully consumes the
    /// table's range are the three known ways this happens (see PivotTableRefreshService.Refresh's
    /// id-or-name fallback doc comment for the full hazard). A table-backed pivot cache that has never
    /// been refreshed since the file was loaded (the normal starting state — WorkbookOpenService never
    /// calls PivotTableRefreshService.Refresh at open time) still identifies its source purely by
    /// <see cref="PivotCacheModel.SourceTableName"/>, with <see cref="PivotCacheModel.SourceTableId"/>
    /// left null. Left alone, that dangling name is exactly what a later rename (or a brand-new table)
    /// reusing the freed name would collide with — the next refresh's null-id fallback would then
    /// resolve the dangling name against that unrelated table and silently rebind the pivot to its
    /// data. Pinning every such cache's SourceTableId to the removed table's own (now-orphaned) id at
    /// the moment the name is freed closes that: the id-based lookup in
    /// PivotTableRefreshService.Refresh then leaves the pivot's last-known extent untouched instead of
    /// ever falling back to a name match against a decoy. A cache that has already established a
    /// different SourceTableId (the post-first-refresh state) is left untouched — this never touches
    /// pivot caches that are already correctly bound. Returns the caches that were pinned so the
    /// caller can null <see cref="PivotCacheModel.SourceTableId"/> back out via
    /// <see cref="UnpinOrphanedPivotCacheSourceTableIds"/> on Undo.
    ///
    /// Also ratchets <see cref="Workbook.NextStructuredTableIdWatermark"/> up to at least
    /// <paramref name="removedTable"/>'s id, unconditionally (even when no pivot cache matches it by
    /// name). This is the ONLY point every table-removal path funnels through, so it is also where a
    /// table that predates any in-session <c>CreateStructuredTableCommand</c> call (e.g. one loaded
    /// straight from a file, whose id the watermark has never seen) gets its id remembered before it's
    /// gone — otherwise a table removed as the very first structured-table action in a session (nothing
    /// yet having called NextTableId while it was still live to raise the live-scanned max) would let a
    /// same-session <c>CreateStructuredTableCommand</c> immediately hand its id right back out. This
    /// also protects a table-connected <see cref="SlicerModel.SourceTableId"/> (which is pure id-based,
    /// with no name fallback of its own to guard) from silently re-attaching to an unrelated new table
    /// that reused its old, dead table's id.
    /// </summary>
    public static List<PivotCacheModel> PinOrphanedPivotCacheSourceTableIds(Workbook workbook, StructuredTableModel removedTable)
    {
        workbook.NextStructuredTableIdWatermark = Math.Max(workbook.NextStructuredTableIdWatermark, removedTable.Id);

        List<PivotCacheModel>? orphaned = null;
        foreach (var cache in workbook.PivotCaches)
        {
            if (cache.SourceType != PivotCacheSourceType.Table || cache.SourceTableId is not null)
                continue;
            if (!string.Equals(cache.SourceTableName, removedTable.Name, StringComparison.OrdinalIgnoreCase))
                continue;

            (orphaned ??= []).Add(cache);
            cache.SourceTableId = removedTable.Id;
        }

        return orphaned ?? [];
    }

    /// <summary>Undoes <see cref="PinOrphanedPivotCacheSourceTableIds"/>: puts SourceTableId back to null.</summary>
    public static void UnpinOrphanedPivotCacheSourceTableIds(IReadOnlyList<PivotCacheModel> orphanedCaches)
    {
        foreach (var cache in orphanedCaches)
            cache.SourceTableId = null;
    }

    public static CommandOutcome RejectPivotTableNameRequired() =>
        new(false, PivotTableNameRequiredMessage);

    public static CommandOutcome RejectPivotTableTargetRangeOnTargetSheet() =>
        new(false, PivotTableTargetRangeOnTargetSheetMessage);

    public static CommandOutcome RejectPivotTableSourceRangeRequiresHeaders() =>
        new(false, PivotTableSourceRangeRequiresHeadersMessage);

    public static CommandOutcome RejectPivotTableFieldIndexOutsideSourceRange() =>
        new(false, PivotTableFieldIndexOutsideSourceRangeMessage);

    public static CommandOutcome RejectPivotTableRequiresDataField() =>
        new(false, PivotTableRequiresDataFieldMessage);

    /// <summary>
    /// R140-commands-pivot-refresh-growth-dataloss: refused when a refresh's growth (the pivot needing
    /// more rows/columns than its previous render used, because the source gained a new distinct
    /// row/column item) would land on a cell that already held unrelated user content. Matches Excel,
    /// which refuses this exact refresh with a warning rather than silently overwriting adjacent data --
    /// see <c>RefreshPivotTableCommand.Apply</c> for the growth-conflict detection and the full rollback
    /// that keeps the sheet untouched when this fires.
    /// </summary>
    public static CommandOutcome RejectPivotRefreshWouldOverwriteData() =>
        new(false, PivotRefreshWouldOverwriteDataMessage);

    /// <summary>
    /// The cells a pivot report covers, Filters area included: what Excel calls TableRange2. An empty
    /// report (after Clear All) covers Excel's three-by-eighteen placeholder.
    /// </summary>
    public static GridRange PivotReportRange(PivotTableModel pivotTable) =>
        PivotHeaderLayout.IsEmptyReport(pivotTable)
            ? PivotHeaderLayout.EmptyReportRange(pivotTable)
            : pivotTable.LastRenderedRange ?? pivotTable.TargetRange;

    /// <summary>
    /// Excel refuses to type, paste, fill, cut or split text into a pivot report's cells, since the
    /// report owns them ("We can't change this part of the PivotTable." when typing). Rejects when
    /// any of <paramref name="cells"/> lies in a pivot report on <paramref name="sheet"/>.
    /// </summary>
    public static CommandOutcome? RejectIfWritesIntoPivot(Sheet sheet, IEnumerable<CellAddress> cells, bool typing = false)
    {
        if (sheet.PivotTables.Count == 0)
            return null;

        var reports = sheet.PivotTables.Select(PivotReportRange).ToList();
        foreach (var cell in cells)
        {
            if (cell.Sheet == sheet.Id && reports.Any(report => report.Contains(cell)))
                return new CommandOutcome(false, typing ? PivotPartMessage : PivotChangeMessage);
        }

        return null;
    }

    /// <summary>Rejects when <paramref name="range"/> overlaps any pivot report on the sheet.</summary>
    public static CommandOutcome? RejectIfOverlapsPivot(Sheet sheet, GridRange range) =>
        sheet.PivotTables.Any(pivot => PivotReportRange(pivot).Overlaps(range))
            ? new CommandOutcome(false, PivotChangeMessage)
            : null;

    /// <summary>
    /// Excel clears a pivot only as a whole: clearing every cell of the report (Filters area
    /// included) removes the pivot, and clearing part of it is refused.
    /// </summary>
    public static CommandOutcome? RejectIfClearsPartOfPivot(Sheet sheet, GridRange range) =>
        sheet.PivotTables.Any(pivot =>
            PivotReportRange(pivot) is var report && report.Overlaps(range) && !range.Contains(report))
            ? new CommandOutcome(false, PivotChangeMessage)
            : null;

    /// <summary>
    /// Whole-row or whole-column insert and delete: a pivot report may move or be deleted as a
    /// whole, but Excel refuses one that would split it, with some rows or columns of the report
    /// shifted (or deleted) and the rest left in place. <paramref name="region"/> is the shifted
    /// region for an insert, or the deleted band for a delete.
    /// </summary>
    public static CommandOutcome? RejectIfSplitsPivot(Sheet sheet, GridRange region) =>
        sheet.PivotTables.Any(pivot =>
            PivotReportRange(pivot) is var report && report.Overlaps(region) && !region.Contains(report))
            ? new CommandOutcome(false, PivotChangeMessage)
            : null;

    /// <summary>Data &gt; Sort on a pivot caption or filter cell, which Excel can't sort from.</summary>
    public static CommandOutcome RejectPivotSortCell() =>
        new(false, PivotSortCellMessage);

    public static CommandOutcome RejectRowRangeOutsideWorksheetBounds() =>
        new(false, RowRangeOutsideWorksheetBoundsMessage);

    public static CommandOutcome RejectColumnRangeOutsideWorksheetBounds() =>
        new(false, ColumnRangeOutsideWorksheetBoundsMessage);

    public static CommandOutcome RejectAllowedEditRangeOnTargetSheet() =>
        new(false, AllowedEditRangeOnTargetSheetMessage);

    public static CommandOutcome RejectCouldNotInsertSubtotalRow() =>
        new(false, CouldNotInsertSubtotalRowMessage);

    public static CommandOutcome RejectStructuredTableNotFound() =>
        new(false, StructuredTableNotFoundMessage);

    public static bool TryFindStructuredTable(
        Sheet sheet,
        int tableId,
        [NotNullWhen(true)] out StructuredTableModel? table)
    {
        foreach (var candidate in sheet.StructuredTables)
        {
            if (candidate.Id == tableId)
            {
                table = candidate;
                return true;
            }
        }

        table = null;
        return false;
    }

    public static bool TryFindStructuredTableIndex(Sheet sheet, int tableId, out int tableIndex)
    {
        for (var i = 0; i < sheet.StructuredTables.Count; i++)
        {
            if (sheet.StructuredTables[i].Id == tableId)
            {
                tableIndex = i;
                return true;
            }
        }

        tableIndex = -1;
        return false;
    }

    public static CommandOutcome RejectStructuredTableHasNoColumns() =>
        new(false, StructuredTableHasNoColumnsMessage);

    /// <summary>
    /// R128: shared "a structured table range cannot absorb a live dynamic-array spill" guard --
    /// factored out of CreateStructuredTableCommand.Apply's original Round-65 spill-overlap check
    /// so ResizeStructuredTableCommand.Apply (which grows/shrinks an EXISTING table's range and had
    /// no equivalent guard at all) uses the exact same rule instead of drifting from it. Excel
    /// enforces the table-vs-spill mutual exclusion symmetrically for create, resize, and move: a
    /// table range that overlaps any live spill member would silently absorb the spilled cells as
    /// static table data, and the next recalculation would then re-run
    /// <see cref="Sheet.IsSpillBlocked"/> (which treats every cell of a
    /// <see cref="StructuredTableModel.Range"/> as occupied, anchor included), turn the spill
    /// formula's anchor into <c>#SPILL!</c>, and permanently blank the members -- RecalcEngine's
    /// <c>ClearSpillRange</c> already ran by the time that happens, so nothing recovers them.
    /// </summary>
    public static CommandOutcome? RejectIfStructuredTableRangeOverlapsSpill(Sheet sheet, GridRange range) =>
        sheet.EnumerateSpillTargetCells().Any(range.Contains)
            ? new CommandOutcome(false, TableOverlapsSpillMessage)
            : null;

    public static CommandOutcome RejectSourceSheetNotFound() =>
        new(false, SourceSheetNotFoundMessage);

    public static CommandOutcome RejectTargetSheetNotFound() =>
        new(false, TargetSheetNotFoundMessage);

    public static string CannotInsertColumnsPastLastColumn(uint count) =>
        $"Cannot insert {count} column(s): data would be pushed past the last column ({CellAddress.MaxCol}).";

    public static string CannotInsertRowsPastLastRow(uint count) =>
        $"Cannot insert {count} row(s): data would be pushed past the last row ({CellAddress.MaxRow}).";

    // M42: Excel's Allow Users to Edit Ranges feature lets each protected range carry its own
    // password (distinct from the sheet password) and prompts for it before allowing an edit inside
    // that range while the sheet is protected. The password is modeled on
    // Sheet.AllowEditRangePasswords (keyed by the same GridRange stored in AllowEditRanges) and
    // round-tripped by XlsxAllowEditRangeMapper; Sheet.UnlockedAllowEditRanges tracks which
    // password-protected ranges the user has already unlocked this session (an in-memory gate, not
    // persisted). A range with no stored password behaves exactly as before: unconditionally
    // editable. The interactive "prompt for the range password" flow itself lives in the shell
    // (outside this file's scope) and is expected to call TryUnlockAllowEditRange below on a correct
    // password before retrying the edit; this guard only enforces the resulting locked/unlocked
    // state.
    public static bool CanEditCell(Workbook workbook, Sheet sheet, CellAddress address)
    {
        if (!sheet.IsProtected)
            return true;

        foreach (var range in sheet.AllowEditRanges)
        {
            if (!range.Contains(address))
                continue;

            if (sheet.UnlockedAllowEditRanges.Contains(range))
                return true;
            if (!IsPasswordProtected(sheet, range))
            {
                // A range that only listed users may edit, with no password: FreeX cannot tell
                // whether the person editing is on the list, so it stays locked, as it is in
                // Excel for anyone who is not.
                if (sheet.AllowEditRangeInfo.GetValueOrDefault(range) is { HasUsers: true })
                    continue;
                return true;
            }
        }

        var styleId = sheet.GetEffectiveStyleId(address.Row, address.Col);
        var style = workbook.GetStyle(styleId);
        return !style.Locked;
    }

    /// <summary>
    /// Whether <paramref name="address"/> may be SELECTED while the sheet is protected, per the
    /// sheet's <see cref="SheetProtectionPermission.SelectLockedCells"/> /
    /// <see cref="SheetProtectionPermission.SelectUnlockedCells"/> permissions (the "Select
    /// locked cells" / "Select unlocked cells" checkboxes in Excel's Protect Sheet dialog).
    /// Distinct from <see cref="CanEditCell"/>, which governs whether an edit is allowed -- Excel
    /// can (and by default does) allow selecting a locked cell without allowing it to be edited;
    /// when "Select locked cells" is unchecked, locked cells cannot be navigated to at all.
    /// </summary>
    public static bool CanSelectCell(Workbook workbook, Sheet sheet, CellAddress address)
    {
        if (!sheet.IsProtected)
            return true;

        var styleId = sheet.GetEffectiveStyleId(address.Row, address.Col);
        var style = workbook.GetStyle(styleId);

        return style.Locked
            ? sheet.ProtectionPermissions.Contains(SheetProtectionPermission.SelectLockedCells)
            : sheet.ProtectionPermissions.Contains(SheetProtectionPermission.SelectUnlockedCells);
    }

    /// <summary>True when <paramref name="range"/> has its own Allow-Edit-Range password set.</summary>
    public static bool IsPasswordProtected(Sheet sheet, GridRange range) =>
        sheet.AllowEditRangePasswords.TryGetValue(range, out var stored) && !string.IsNullOrEmpty(stored);

    /// <summary>
    /// Verifies <paramref name="password"/> against <paramref name="range"/>'s stored Allow-Edit-Range
    /// password and, on success, marks the range unlocked for the remainder of the session (see
    /// <see cref="Sheet.UnlockedAllowEditRanges"/>) so subsequent edits in it are not re-prompted.
    /// Returns false without unlocking anything when the range has no password or the password does
    /// not match.
    /// </summary>
    public static bool TryUnlockAllowEditRange(Sheet sheet, GridRange range, string? password)
    {
        if (!sheet.AllowEditRangePasswords.TryGetValue(range, out var stored) || string.IsNullOrEmpty(stored))
            return false;

        if (!ProtectionPasswordHelper.VerifyStoredPassword(stored, password))
            return false;

        sheet.UnlockedAllowEditRanges.Add(range);
        return true;
    }

    /// <summary>
    /// Rejects an edit/delete of <paramref name="addresses"/> if any of them belongs to a legacy CSE
    /// array or a dynamic-array spill range whose full anchor+extent is not entirely included in
    /// <paramref name="addresses"/>. Mirrors Excel's "You cannot change part of an array" rule: a
    /// single member cannot be edited or cleared in isolation, but selecting and editing/clearing
    /// the whole array range at once is allowed. A modern dynamic array's anchor cell is a further
    /// exception -- see the R112-array-anchor-edit carve-out below -- it can always be re-typed or
    /// replaced directly, unlike a legacy Ctrl+Shift+Enter (CSE) array's anchor, which still
    /// requires the whole originally-declared range to be selected/edited as a unit.
    /// </summary>
    /// <param name="allowDynamicSpillMemberWrite">
    /// R123-dynamic-spill-member-write: true for callers that write literal content directly into
    /// the given <paramref name="addresses"/> -- EditCellsCommand (typing), the paste family
    /// (PasteCellsCommand/PasteSpecialCommand/ExternalTextPasteSpecialCommand/CopyRangeCommand),
    /// ClearContentsCommand (Delete key), and the fill family (FillCellsCommand/AutofillCommand).
    /// In real Excel, a modern dynamic array's live spill has NO "you cannot change part of an
    /// array" restriction at all -- clicking any individual spill member (anchor or not) and
    /// typing/pasting/clearing it is a normal edit that stores the literal value and lets the
    /// owning formula re-evaluate to #SPILL! (Sheet.IsSpillBlocked / RecalcEngine's
    /// _spillBlockedAnchors machinery then surfaces and later recovers from that state). Only a
    /// legacy Ctrl+Shift+Enter (CSE) array keeps the whole-range restriction. Defaults to false so
    /// structural/relocation commands (Insert/Delete Rows/Columns/Cells, Sort, Move Range, Remove
    /// Duplicates) keep rejecting ANY partial split of a dynamic-array spill's footprint exactly as
    /// before -- those commands physically shift cell positions rather than writing content into a
    /// user-selected cell, a different Excel rule this parameter does not address.
    /// </param>
    public static CommandOutcome? RejectIfSplitsArray(
        Sheet sheet,
        IEnumerable<CellAddress> addresses,
        bool allowDynamicSpillMemberWrite = false)
    {
        if (!RequiresArraySplitValidation(sheet))
            return null;

        var orderedAddresses = addresses as IReadOnlyList<CellAddress> ?? addresses.ToArray();
        HashSet<CellAddress>? addressSet = null;
        HashSet<CellAddress>? validatedArrayAnchors = null;
        HashSet<GridRange>? validatedDataTableRanges = null;

        foreach (var address in orderedAddresses)
        {
            if (sheet.HasArrayOrSpillMembers && sheet.TryGetArrayExtent(address, out var anchor, out var rows, out var cols))
            {
                addressSet ??= new HashSet<CellAddress>(orderedAddresses);

                var isLegacyCseArray = (sheet.GetCell(anchor)?.LegacyArrayRows ?? 0) > 0;

                // R112-array-anchor-edit: editing/clearing a modern dynamic-array formula's anchor
                // cell directly is always allowed in real Excel, even when the rest of its live
                // spill is not part of the edit -- that's the defining UX difference from a legacy
                // CSE array, whose anchor still requires the whole declared range to be selected.
                // The edit naturally clears/re-establishes the spill via SetCell's ClearSpillRange
                // side effect, so skip the "every member must be included" check for this array
                // when the address IS its own anchor and the anchor is not a legacy fixed-extent
                // CSE formula (Cell.LegacyArrayRows == 0). Any other split shape -- a non-anchor
                // member alone, or the anchor together with only some of the body -- still falls
                // through to the ordinary rejecting check below.
                if (address.Equals(anchor) && !isLegacyCseArray)
                    continue;

                // R123-dynamic-spill-member-write: for the opted-in content-write callers above, a
                // non-anchor member of a LIVE DYNAMIC ARRAY spill is just as directly writable as
                // the anchor is -- real Excel has no "whole array must be selected" rule for a
                // modern dynamic array at all, unlike a legacy CSE array. Skip the membership check
                // entirely for this array; the write proceeds as an ordinary cell mutation. The
                // owning anchor's next recalculation then detects the now-occupied cell via
                // Sheet.IsSpillBlocked -- guaranteed to actually happen in the very same recalc
                // pass as this write because RecalcEngine.Recalculate's
                // ExpandChangedCellsWithSpillMemberAnchors (R124-calc-spill-member-write-anchor-recalc)
                // adds the anchor to the changed-cell set whenever a changed address is a non-anchor
                // member of a still-registered live spill, even though the anchor's own formula
                // (typically reference-free, e.g. "=SEQUENCE(3,1)") has no dependency-graph edge
                // back to this cell.
                if (allowDynamicSpillMemberWrite && !isLegacyCseArray)
                    continue;

                if ((validatedArrayAnchors ??= []).Add(anchor))
                {
                    for (var r = 0u; r < rows; r++)
                    {
                        for (var c = 0u; c < cols; c++)
                        {
                            var member = new CellAddress(anchor.Sheet, anchor.Row + r, anchor.Col + c);
                            if (!addressSet.Contains(member))
                                return new CommandOutcome(false, CannotChangePartOfArrayMessage);
                        }
                    }
                }
            }

            // R90-app-goalseek-whatif-5-3: a What-If Analysis Data Table's result body is a single
            // logical array (Excel's {=TABLE(,...)}) even though FreeX stores it as plain per-cell
            // formulas — block editing/deleting just one interior cell, matching Excel's "You cannot
            // change part of a Data Table.", while still allowing the whole body to be replaced at once.
            if (sheet.HasDataTableRanges && sheet.TryGetDataTableRange(address, out var dataTableRange))
            {
                addressSet ??= new HashSet<CellAddress>(orderedAddresses);

                if ((validatedDataTableRanges ??= []).Add(dataTableRange))
                {
                    foreach (var member in dataTableRange.AllCells())
                    {
                        if (!addressSet.Contains(member))
                            return new CommandOutcome(false, CannotChangePartOfDataTableMessage);
                    }
                }
            }
        }

        return null;
    }

    internal static bool RequiresArraySplitValidation(Sheet sheet) =>
        sheet.HasArrayOrSpillMembers || sheet.HasDataTableRanges;

    public static CommandOutcome? RejectInvalidFilterRange(
        SheetId sheetId,
        GridRange range,
        uint filterColOffset)
    {
        if (range.Start.Sheet != sheetId || range.End.Sheet != sheetId)
            return new CommandOutcome(false, "Filter range must be on the target sheet.");

        if (!WorksheetBounds.IsValidAddress(range.Start) || !WorksheetBounds.IsValidAddress(range.End))
            return new CommandOutcome(false, "Filter range is outside the worksheet bounds.");

        if (filterColOffset >= range.ColCount)
            return new CommandOutcome(false, "Filter column offset is outside the filter range.");

        return null;
    }

    /// <summary>
    /// r586: a worksheet AutoFilter must not overlap a structured table, because FreeX cannot RELOAD
    /// the file it would save. ClosedXML refuses the combination on load
    /// ("The range ... overlaps with the worksheet's autofilter"), so allowing the command to set one
    /// let a user produce a workbook this application cannot open -- the worst outcome an edit can
    /// have.
    /// <para>
    /// Excel has no such state either: clicking Filter inside a table toggles the TABLE's own filter
    /// rather than creating a worksheet AutoFilter over it. Rejecting is therefore the aligned
    /// minimum, and it leaves the table's own filter -- the thing the user was reaching for --
    /// untouched and still available.
    /// </para>
    /// </summary>
    public static CommandOutcome? RejectFilterRangeOverlappingStructuredTable(Sheet sheet, GridRange range)
    {
        foreach (var table in sheet.StructuredTables)
        {
            if (table.Range.Overlaps(range))
            {
                return new CommandOutcome(
                    false,
                    "That range is part of table '" + table.Name + "', which has its own filter.");
            }
        }

        return null;
    }
}
