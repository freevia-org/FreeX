using FreeX.Core.Model;

namespace FreeX.Core.Commands;

file static class PivotTableSlicerCommandLookups
{
    public static SlicerModel? FindSlicer(Workbook workbook, string? slicerName)
    {
        foreach (var slicer in workbook.Slicers)
        {
            if (string.Equals(slicer.Name, slicerName, StringComparison.OrdinalIgnoreCase))
                return slicer;
        }

        return null;
    }

    public static int FindSourceFieldIndex(IReadOnlyList<string> headers, string? sourceFieldName, StringComparison comparison)
    {
        for (var index = 0; index < headers.Count; index++)
        {
            if (string.Equals(headers[index], sourceFieldName, comparison))
                return index;
        }

        return -1;
    }

    /// <summary>Finds the sheet + table for a table-connected slicer's <see cref="SlicerModel.SourceTableId"/>.</summary>
    public static (Sheet Sheet, StructuredTableModel Table)? FindSourceTable(Workbook workbook, int tableId)
    {
        foreach (var sheet in workbook.Sheets)
        {
            if (CommandGuards.TryFindStructuredTable(sheet, tableId, out var table))
                return (sheet, table);
        }

        return null;
    }

    /// <summary>Maps a table-slicer's <see cref="SlicerModel.SourceTableColumnId"/> to the table column's 0-based offset.</summary>
    public static int FindTableColumnOffset(StructuredTableModel table, int columnId)
    {
        for (var index = 0; index < table.Columns.Count; index++)
        {
            if (table.Columns[index].Id == columnId)
                return index;
        }

        return -1;
    }
}

public sealed class SetSlicerSelectionCommand : IWorkbookCommand, IRowColumnLayoutCommand
{
    private readonly string _slicerName;
    private readonly IReadOnlyList<string> _selectedItems;
    private SlicerSelectionSnapshot? _snapshot;
    private List<(Sheet Sheet, PivotTableModel PivotTable, List<(CellAddress Address, Cell? Cell)> Snapshot)>? _targetSnapshots;
    // R141-commands-slicer-timeline-multipivot-merge-loss: see PivotTableSlicerTimelineCommandHelpers.
    // SnapshotMergedRegions's doc comment -- ClearRenderedRange (called for EVERY target, including ones
    // that already refreshed successfully) unmerges any merged region overlapping the cleared footprint,
    // and nothing else ever re-adds them, so both the growth-guard rollback and ordinary undo need this
    // to avoid permanently destroying merged-cell formatting.
    private List<(Sheet Sheet, List<GridRange> MergedRegions)>? _mergedRegionsSnapshot;
    private TableSlicerSelectionSnapshot? _tableSnapshot;

    public SetSlicerSelectionCommand(string slicerName, IReadOnlyList<string> selectedItems)
    {
        _slicerName = slicerName;
        _selectedItems = selectedItems;
    }

    public string Label => "Set Slicer Selection";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var slicer = PivotTableSlicerCommandLookups.FindSlicer(ctx.Workbook, _slicerName);
        if (slicer is null)
            return new CommandOutcome(false, "Slicer was not found.");

        // H11: a Table slicer (SourceTableId/SourceTableColumnId set, no connected PivotTable) filters
        // its referenced structured table directly instead of a pivot field.
        if (slicer.SourceTableId is { } tableId && slicer.SourceTableColumnId is { } columnId)
            return ApplyTableSlicer(ctx, slicer, tableId, columnId);

        if (string.IsNullOrWhiteSpace(slicer.SourcePivotTableName) ||
            string.IsNullOrWhiteSpace(slicer.SourceFieldName))
        {
            return new CommandOutcome(false, "Slicer is not connected to a PivotTable field.");
        }

        // R133x-commands-slicer-timeline-multipivot-runtime: a slicer can drive SEVERAL pivot tables at
        // once (Excel's "Report Connections") -- resolve every connection (ConnectedPivotTableNames,
        // primary first), not just the single primary SourcePivotTableName, or every connection past the
        // first silently stops being filtered by this control even though the R133 persistence fix keeps
        // the file recording all of them.
        var connectedNames = PivotTableSlicerTimelineCommandHelpers.ResolveConnectedPivotTableNames(
            slicer.SourcePivotTableName, slicer.ConnectedPivotTableNames);

        var targets = new List<(Sheet Sheet, PivotTableModel PivotTable)>();
        foreach (var name in connectedNames)
        {
            var resolved = PivotTableSlicerTimelineCommandHelpers.FindConnectedPivotTable(ctx.Workbook, name);
            if (resolved is null)
            {
                // The primary connection missing is a hard failure (pre-existing behavior); a stale
                // secondary connection (e.g. a pivot table deleted outside this slicer's knowledge) is
                // skipped so the still-valid connections keep working.
                if (string.Equals(name, slicer.SourcePivotTableName, StringComparison.OrdinalIgnoreCase))
                    return PivotTableSlicerTimelineCommandGuards.ConnectedPivotTableNotFound();
                continue;
            }

            targets.Add(resolved.Value);
        }

        if (targets.Count == 0)
            return PivotTableSlicerTimelineCommandGuards.ConnectedPivotTableNotFound();

        // Check protection of BOTH each connected pivot table's own sheet AND the sheet the slicer
        // widget itself is anchored on (slicer.SourceSheetName) — they can differ when the slicer is
        // placed on a dashboard sheet that filters pivots living elsewhere. Validate every target BEFORE
        // mutating anything so a protected connection blocks the whole selection change, not just part
        // of it.
        foreach (var (targetSheet, _) in targets)
        {
            if (PivotTableSlicerTimelineCommandGuards.RejectIfEitherSheetProtected(ctx.Workbook, targetSheet, slicer.SourceSheetName) is { } protectedOutcome)
                return protectedOutcome;
        }

        var resolvedTargets = new List<(Sheet Sheet, PivotTableModel PivotTable, int SourceFieldIndex)>();
        foreach (var (targetSheet, pivotTable) in targets)
        {
            var sourceSheet = ctx.Workbook.GetSheet(pivotTable.SourceRange.Start.Sheet) ?? targetSheet;
            var headers = PivotTableSlicerTimelineCommandHelpers.ReadPivotHeaders(sourceSheet, pivotTable);
            var sourceFieldIndex = PivotTableSlicerCommandLookups.FindSourceFieldIndex(
                headers,
                slicer.SourceFieldName,
                StringComparison.OrdinalIgnoreCase);
            // SourceFieldIndex is ONE field on the slicer, but this loop visits every pivot table the
            // slicer is connected to (Excel's Report Connections). Reading or writing it for a
            // connected pivot other than the slicer's own source would mix positions between pivots
            // that need not share a column order -- which corrupts the wrong pivot's filter rather
            // than merely leaving it stale. So the position fallback, and the write-back that feeds
            // it, are both scoped to the source pivot; every other connected pivot keeps the
            // by-name-only behaviour it had before.
            var isSourcePivot = string.Equals(
                pivotTable.Name,
                slicer.SourcePivotTableName,
                StringComparison.OrdinalIgnoreCase);

            if (sourceFieldIndex < 0)
            {
                // R163-pivotslicer-rename-resilience: SourceFieldName is captured once, at slicer
                // creation, and never updated -- if the source header this slicer is bound to gets
                // retyped to a new name, the by-name lookup above fails forever even though
                // PivotCacheFieldFactory.ReconcileFields keeps the underlying cache field at the SAME
                // POSITION across the refresh (only its Name changes). Fall back to the slicer's
                // last-known position and self-heal SourceFieldName to the new header text, so an
                // ordinary rename+refresh doesn't permanently kill the slicer.
                if (isSourcePivot
                    && slicer.SourceFieldIndex is { } lastKnownIndex
                    && lastKnownIndex >= 0
                    && lastKnownIndex < headers.Count)
                {
                    sourceFieldIndex = lastKnownIndex;
                    slicer.SourceFieldName = headers[lastKnownIndex];
                }
                else if (isSourcePivot)
                {
                    return PivotTableSlicerTimelineCommandGuards.ConnectedPivotTableFieldNotFound();
                }
                else
                {
                    continue;
                }
            }

            if (isSourcePivot)
                slicer.SourceFieldIndex = sourceFieldIndex;

            resolvedTargets.Add((targetSheet, pivotTable, sourceFieldIndex));
        }

        if (resolvedTargets.Count == 0)
            return PivotTableSlicerTimelineCommandGuards.ConnectedPivotTableFieldNotFound();

        _snapshot = SlicerSelectionSnapshot.Capture(slicer, resolvedTargets);
        _targetSnapshots = resolvedTargets
            .Select(t => (t.Sheet, t.PivotTable, AddPivotTableCommand.Snapshot(t.Sheet, t.PivotTable.LastRenderedRange ?? t.PivotTable.TargetRange)))
            .ToList();
        _mergedRegionsSnapshot = PivotTableSlicerTimelineCommandHelpers.SnapshotMergedRegions(resolvedTargets.Select(t => t.Sheet));

        slicer.SelectedItems.Clear();
        slicer.SelectedItems.AddRange(_selectedItems.Where(item => !string.IsNullOrWhiteSpace(item)).Distinct(StringComparer.OrdinalIgnoreCase));
        // This command is the ONLY place a user selection change (including a Clear-Filter, which
        // passes an empty list) reaches the model, so mark the selection as explicitly captured — an
        // empty SelectedItems from here on means "user cleared to select-all", not "never touched".
        slicer.SelectionCaptured = true;

        // R140-remediation2-growth-guard-multipivot-baseline-cost: shared across every target in this
        // loop so N connected pivots on the SAME sheet (the common Report-Connections case) pay ONE
        // whole-sheet occupied-cell clone, not N -- see PivotTableRefreshService.GrowthGuard.cs. Scoped
        // to this single Apply() call only; never reused across commands.
        var growthGuardCache = new PivotTableRefreshService.GrowthGuardSheetCache();

        foreach (var (targetSheet, pivotTable, sourceFieldIndex) in resolvedTargets)
        {
            // H10: a slicer can be connected to a field that was never dragged into Row/Column/PageFields.
            // Excel still filters the pivot in that case (the field acts as a page/report filter); without
            // this, ReplaceSelectedItems below would be a no-op against all three lists and the command
            // would report success while leaving the pivot completely unfiltered.
            PivotTableSlicerTimelineCommandHelpers.EnsureFieldInLayout(pivotTable.RowFields, pivotTable.ColumnFields, pivotTable.PageFields, sourceFieldIndex);
            PivotTableSlicerTimelineCommandHelpers.ReplaceSelectedItems(pivotTable.RowFields, sourceFieldIndex, slicer.SelectedItems);
            PivotTableSlicerTimelineCommandHelpers.ReplaceSelectedItems(pivotTable.ColumnFields, sourceFieldIndex, slicer.SelectedItems);
            PivotTableSlicerTimelineCommandHelpers.ReplaceSelectedItems(pivotTable.PageFields, sourceFieldIndex, slicer.SelectedItems);

            // R140-remediation-pivot-refresh-growth-guard-completeness: a selection change can bring
            // previously-filtered-out row/column items back into view, which can grow ANY connected
            // pivot's footprint past its previous render -- see PivotTableRefreshService.GrowthGuard.cs.
            // A slicer can drive several pivot tables at once (R133x), so a conflict on ANY one of them
            // must fail the whole command atomically: RestoreAllSlicerTargets (below) rolls every
            // connected pivot processed so far back to its pre-Apply state, mirroring Revert() exactly
            // -- safe to run even for the pivot the guard itself just finished rolling back, since that
            // pivot's OWN pre-loop cell snapshot covers precisely the same footprint the guard just
            // restored, so this is a same-value no-op for it.
            var baseline = PivotTableRefreshService.CaptureGrowthGuardBaseline(targetSheet, pivotTable, growthGuardCache);
            if (PivotTableRefreshService.RefreshGuarded(ctx.Workbook, targetSheet, pivotTable, baseline, RestoreAllSlicerTargets) is { } failure)
            {
                _snapshot = null;
                _targetSnapshots = null;
                _mergedRegionsSnapshot = null;
                return failure;
            }
            // R140-remediation2-growth-guard-multipivot-baseline-cost: patch the shared cache with what
            // THIS pivot just rendered, bounded to its own footprint, so the NEXT target on the same
            // sheet sees it as occupied instead of re-cloning the whole sheet to find out.
            growthGuardCache.SyncAfterRefresh(targetSheet, baseline, pivotTable);
            // R134-commands-pivotchart-stale-datarange: a slicer selection change re-filters the pivot's
            // rows (Refresh above), which moves/shrinks/grows its materialized output range -- without
            // this, a PivotChart bound to this pivot table keeps rendering the cells the pivot occupied
            // BEFORE the selection change, silently inconsistent with the pivot right next to it.
            PivotTableRefreshService.UpdateBoundPivotCharts(ctx.Workbook, targetSheet, pivotTable);
        }

        return new CommandOutcome(
            true,
            AffectedCells: resolvedTargets.Select(t => t.PivotTable.TargetRange.Start).ToArray(),
            IsNoOp: NothingChanged(ctx, slicer, columnOffset: -1));

        void RestoreAllSlicerTargets()
        {
            if (_snapshot is not { } snap)
                return;

            foreach (var pts in snap.PivotTables)
                PivotTableRefreshService.ClearRenderedRange(pts.Sheet, pts.PivotTable.LastRenderedRange);
            snap.Restore(slicer);
            if (_targetSnapshots is not null)
                foreach (var (targetCellSheet, _, cellSnapshot) in _targetSnapshots)
                    AddPivotTableCommand.Restore(targetCellSheet, cellSnapshot);
            // R141-commands-slicer-timeline-multipivot-merge-loss: the ClearRenderedRange loop above
            // unmerges every merged region overlapping EACH target's rendered footprint -- including
            // targets that already refreshed successfully before a LATER target's growth-guard conflict
            // forced this whole-command rollback -- and AddPivotTableCommand.Restore only replays cell
            // VALUES, never merges. Put every affected sheet's pre-Apply merged regions back, or a
            // rejected multi-pivot selection change permanently destroys merge formatting that was never
            // supposed to change.
            PivotTableSlicerTimelineCommandHelpers.RestoreMergedRegions(_mergedRegionsSnapshot);
        }
    }

    private CommandOutcome ApplyTableSlicer(ICommandContext ctx, SlicerModel slicer, int tableId, int columnId)
    {
        var source = PivotTableSlicerCommandLookups.FindSourceTable(ctx.Workbook, tableId);
        if (source is null)
            return CommandGuards.RejectStructuredTableNotFound();

        var (sheet, table) = source.Value;
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UseAutoFilter) is { } protectedOutcome)
            return protectedOutcome;

        var columnOffset = PivotTableSlicerCommandLookups.FindTableColumnOffset(table, columnId);
        if (columnOffset < 0)
            return PivotTableSlicerTimelineCommandGuards.ConnectedPivotTableFieldNotFound();

        var normalizedSelection = _selectedItems
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        _tableSnapshot = TableSlicerSelectionSnapshot.Capture(slicer, table, columnOffset);

        slicer.SelectedItems.Clear();
        slicer.SelectedItems.AddRange(normalizedSelection);
        slicer.SelectionCaptured = true;

        // Applying a value filter on the referenced table column is the Excel-equivalent of a table
        // slicer selection: it hides every row whose value in that column isn't selected, mirroring
        // FilterCommand/ApplyStructuredTableFiltersCommand's own "hide rows" mechanism instead of
        // inventing a parallel one.
        table.FilterColumns.RemoveAll(filter => filter.ColumnId == columnOffset);
        if (normalizedSelection.Count > 0)
            table.FilterColumns.Add(new StructuredTableFilterColumnModel(columnOffset, normalizedSelection));

        new ApplyStructuredTableFiltersCommand(sheet.Id, tableId).Apply(ctx);

        return new CommandOutcome(
            true,
            AffectedCells: [table.Range.Start],
            IsNoOp: NothingChanged(ctx, slicer, columnOffset));
    }

    /// <summary>
    /// r263: re-clicking a slicer tile back to the selection already in effect -- or re-applying a
    /// saved report connection -- writes the same selection and re-renders the same pivots. Without
    /// this the command still pushed an undo entry, and UndoRedoStack.Push clears the redo stack,
    /// destroying a real edit the user could have redone.
    ///
    /// <para>POST-HOC over everything Revert restores on the PIVOT path: the slicer's own selection
    /// and each bound pivot's field state (through the snapshot), the re-rendered cell blocks, and
    /// the merged regions those re-renders can strip.</para>
    /// </summary>
    /// <para>The command has TWO mutually exclusive paths with disjoint undo records -- a slicer
    /// bound to pivots re-renders them, one bound to a structured table writes a value filter on a
    /// table column -- so this decides on whichever path actually ran. Keeping it as ONE decision is
    /// what lets the r237 contract see that all four snapshot fields participate; two decisions, one
    /// per path, hid half of them from it.</para>
    /// </summary>
    private bool NothingChanged(ICommandContext ctx, SlicerModel slicer, int columnOffset)
    {
        if (_tableSnapshot is not null)
            return _tableSnapshot.Matches(ctx, slicer, columnOffset);

        return _snapshot is not null
            && _snapshot.Matches(slicer)
            && TargetSnapshotsUnchanged(_targetSnapshots)
            && MergedRegionsUnchanged(_mergedRegionsSnapshot);
    }

    private static bool TargetSnapshotsUnchanged(
        List<(Sheet Sheet, PivotTableModel PivotTable, List<(CellAddress Address, Cell? Cell)> Snapshot)>? targetSnapshots)
    {
        if (targetSnapshots is null)
            return true;

        foreach (var (sheet, _, snapshot) in targetSnapshots)
        {
            if (!PivotSnapshotComparison.RenderedCellsUnchanged(sheet, snapshot))
                return false;
        }

        return true;
    }

    private static bool MergedRegionsUnchanged(List<(Sheet Sheet, List<GridRange> MergedRegions)>? mergedRegionsSnapshot)
    {
        if (mergedRegionsSnapshot is null)
            return true;

        foreach (var (sheet, captured) in mergedRegionsSnapshot)
        {
            // The capture is per sheet and unscoped, so the comparison is too.
            if (sheet.MergedRegions.Count != captured.Count)
                return false;
            foreach (var region in captured)
            {
                if (!sheet.MergedRegions.Contains(region))
                    return false;
            }
        }

        return true;
    }

    public void Revert(ICommandContext ctx)
    {
        var slicer = PivotTableSlicerCommandLookups.FindSlicer(ctx.Workbook, _slicerName);

        if (_tableSnapshot is { } tableSnapshot)
        {
            if (slicer is not null)
                tableSnapshot.Restore(ctx, slicer);

            _tableSnapshot = null;
            return;
        }

        if (slicer is not null && _snapshot is not null)
        {
            // Clear each affected pivot's CURRENT rendered range (post-Apply) before the snapshot
            // restores RowFields/ColumnFields/PageFields/LastRenderedRange back to their pre-Apply
            // values, mirroring the single-pivot original ordering for every connected pivot table.
            // Uses the DIRECT sheet/pivot-table object references captured at Apply time (not a
            // by-name re-lookup) so a rename applied after this command (e.g. RenamePivotTableCommand
            // sitting above this one on the undo stack) can never make the restore silently miss its
            // target -- the same live objects that were mutated are the ones restored.
            foreach (var snapshot in _snapshot.PivotTables)
                PivotTableRefreshService.ClearRenderedRange(snapshot.Sheet, snapshot.PivotTable.LastRenderedRange);

            _snapshot.Restore(slicer);

            if (_targetSnapshots is not null)
            {
                foreach (var (sheet, _, cellSnapshot) in _targetSnapshots)
                    AddPivotTableCommand.Restore(sheet, cellSnapshot);
            }

            // R141-commands-slicer-timeline-multipivot-merge-loss: identical fix as the Apply-side
            // RestoreAllSlicerTargets rollback -- the ClearRenderedRange loop above unmerges every merged
            // region overlapping each pivot's rendered footprint, and AddPivotTableCommand.Restore only
            // replays cell VALUES, so Undo needs this too or undoing a slicer selection change would
            // permanently destroy merge formatting on every connected pivot.
            PivotTableSlicerTimelineCommandHelpers.RestoreMergedRegions(_mergedRegionsSnapshot);

            // R134-commands-pivotchart-stale-datarange: point every affected pivot's bound PivotChart(s)
            // back at the just-restored (pre-Apply) output range, mirroring the Apply-side sync above --
            // otherwise Undo puts the pivot's cells back but leaves the chart still rendering the
            // post-Apply range.
            foreach (var snapshot in _snapshot.PivotTables)
                PivotTableRefreshService.UpdateBoundPivotCharts(ctx.Workbook, snapshot.Sheet, snapshot.PivotTable);
        }

        _snapshot = null;
        _targetSnapshots = null;
        _mergedRegionsSnapshot = null;
    }

    private sealed record TableSlicerSelectionSnapshot(
        IReadOnlyList<string> SelectedItems,
        bool SelectionCaptured,
        int TableId,
        int ColumnOffset,
        StructuredTableFilterColumnModel? PreviousFilterColumn)
    {
        public static TableSlicerSelectionSnapshot Capture(SlicerModel slicer, StructuredTableModel table, int columnOffset) =>
            new(
                slicer.SelectedItems.ToList(),
                slicer.SelectionCaptured,
                table.Id,
                columnOffset,
                table.FilterColumns.FirstOrDefault(filter => filter.ColumnId == columnOffset));

        /// <summary>
        /// r263: true when everything Capture recorded still holds. Content comparison throughout --
        /// SelectedItems is a fresh list on every capture, and the filter column is a record carrying
        /// its own collections, compared through the r254 comparison rather than <c>==</c>.
        /// </summary>
        public bool Matches(ICommandContext ctx, SlicerModel slicer, int columnOffset)
        {
            if (!PivotSnapshotComparison.SameStrings(SelectedItems, slicer.SelectedItems)
                || SelectionCaptured != slicer.SelectionCaptured
                || ColumnOffset != columnOffset)
            {
                return false;
            }

            if (PivotTableSlicerCommandLookups.FindSourceTable(ctx.Workbook, TableId) is not { } source)
                return true;

            var current = source.Table.FilterColumns.FirstOrDefault(filter => filter.ColumnId == columnOffset);
            return PreviousFilterColumn.SameAs(current);
        }

        public void Restore(ICommandContext ctx, SlicerModel slicer)
        {
            slicer.SelectedItems.Clear();
            slicer.SelectedItems.AddRange(SelectedItems);
            slicer.SelectionCaptured = SelectionCaptured;

            if (PivotTableSlicerCommandLookups.FindSourceTable(ctx.Workbook, TableId) is not { } source)
                return;

            var (sheet, table) = source;
            table.FilterColumns.RemoveAll(filter => filter.ColumnId == ColumnOffset);
            if (PreviousFilterColumn is not null)
                table.FilterColumns.Add(PreviousFilterColumn);

            new ApplyStructuredTableFiltersCommand(sheet.Id, table.Id).Apply(ctx);
        }
    }

    /// <summary>
    /// R133x-commands-slicer-timeline-multipivot-runtime: the slicer-level selection (SelectedItems/
    /// SelectionCaptured) is captured ONCE, but the pivot-table-level layout (RowFields/ColumnFields/
    /// PageFields/LastRenderedRange) is captured per CONNECTED pivot table -- a single slicer selection
    /// can mutate several pivot tables at once, and undo must restore every one of them, not just the
    /// primary connection. Each entry holds a DIRECT reference to the mutated <see cref="PivotTableModel"/>
    /// (not its name), so restoring never depends on a by-name re-lookup that a rename applied between
    /// Apply and Revert (by another command sitting above this one on the undo stack) could invalidate.
    /// </summary>
    private sealed record SlicerSelectionSnapshot(
        IReadOnlyList<string> SelectedItems,
        bool SelectionCaptured,
        IReadOnlyList<PivotTableTargetStateSnapshot> PivotTables)
    {
        public static SlicerSelectionSnapshot Capture(
            SlicerModel slicer, IReadOnlyList<(Sheet Sheet, PivotTableModel PivotTable, int SourceFieldIndex)> targets) =>
            new(
                slicer.SelectedItems.ToList(),
                slicer.SelectionCaptured,
                targets.Select(t => PivotTableTargetStateSnapshot.Capture(t.Sheet, t.PivotTable)).ToList());

        /// <summary>
        /// r263: true when everything Capture recorded still holds. The per-pivot half goes through
        /// <c>PivotFieldLayoutStateSnapshot.Matches</c> (r256), because those field lists are rebuilt
        /// by the re-render and record equality would compare them by reference.
        /// </summary>
        public bool Matches(SlicerModel slicer)
        {
            if (!PivotSnapshotComparison.SameStrings(SelectedItems, slicer.SelectedItems)
                || SelectionCaptured != slicer.SelectionCaptured)
            {
                return false;
            }

            foreach (var snapshot in PivotTables)
            {
                if (!snapshot.State.Matches(snapshot.PivotTable))
                    return false;
            }

            return true;
        }

        public void Restore(SlicerModel slicer)
        {
            slicer.SelectedItems.Clear();
            slicer.SelectedItems.AddRange(SelectedItems);
            slicer.SelectionCaptured = SelectionCaptured;

            foreach (var snapshot in PivotTables)
                snapshot.Restore();
        }
    }
}

public sealed class AddSlicerCommand : IWorkbookCommand
{
    private readonly string _slicerName;
    private readonly string _pivotTableName;
    private readonly string _sourceFieldName;
    private SlicerModel? _addedSlicer;

    public AddSlicerCommand(string slicerName, string pivotTableName, string sourceFieldName)
    {
        _slicerName = slicerName;
        _pivotTableName = pivotTableName;
        _sourceFieldName = sourceFieldName;
    }

    public string Label => "Insert Slicer";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (string.IsNullOrWhiteSpace(_slicerName) ||
            string.IsNullOrWhiteSpace(_pivotTableName) ||
            string.IsNullOrWhiteSpace(_sourceFieldName))
        {
            return new CommandOutcome(false, "Slicer name, PivotTable, and field are required.");
        }

        if (PivotTableSlicerCommandLookups.FindSlicer(ctx.Workbook, _slicerName.Trim()) is not null)
            return new CommandOutcome(false, "A slicer with that name already exists.");

        var target = PivotTableSlicerTimelineCommandHelpers.FindConnectedPivotTable(ctx.Workbook, _pivotTableName);
        if (target is null)
            return PivotTableSlicerTimelineCommandGuards.ConnectedPivotTableNotFound();
        if (CommandGuards.RejectIfProtectedWithoutPermission(target.Value.Sheet, SheetProtectionPermission.UsePivotTableReports) is { } protectedOutcome)
            return protectedOutcome;
        if (PivotTableSlicerTimelineCommandGuards.RejectIfEditObjectsBlocked(target.Value.Sheet) is { } objectProtectedOutcome)
            return objectProtectedOutcome;

        var sourceSheet = ctx.Workbook.GetSheet(target.Value.PivotTable.SourceRange.Start.Sheet) ?? target.Value.Sheet;
        var headers = PivotTableSlicerTimelineCommandHelpers.ReadPivotHeaders(sourceSheet, target.Value.PivotTable);
        var sourceFieldIndex = PivotTableSlicerCommandLookups.FindSourceFieldIndex(
            headers,
            _sourceFieldName,
            StringComparison.CurrentCultureIgnoreCase);
        if (sourceFieldIndex < 0)
            return PivotTableSlicerTimelineCommandGuards.ConnectedPivotTableFieldNotFound();

        var slicer = new SlicerModel
        {
            Name = _slicerName.Trim(),
            CacheName = $"Slicer_{PivotTableSlicerTimelineCommandHelpers.SanitizeCacheName(_slicerName, "Slicer")}",
            SourcePivotTableName = target.Value.PivotTable.Name,
            SourceSheetName = target.Value.Sheet.Name,
            SourceFieldName = headers[sourceFieldIndex],
            // R163-pivotslicer-rename-resilience: seed the position alongside the name so a later
            // rename of this header can be self-healed by SetSlicerSelectionCommand.Apply instead of
            // permanently breaking this slicer -- see SlicerModel.SourceFieldIndex.
            SourceFieldIndex = sourceFieldIndex,
            DrawingAnchor = PivotTableFloatingControlAnchor.CreateDefault(target.Value.PivotTable),
            // R114-commands-pivot-sharedItems: SlicerItemResolver.ResolveAvailableItems only resolves a
            // pivot slicer's items when CacheItems is non-empty (mirroring the native
            // <data><tabular><items> list a loaded workbook's slicer cache carries) -- a freshly
            // inserted slicer with an empty CacheItems can never show any filter button, even once its
            // bound field's SharedItems is populated. Seed one cache item per shared item, all selected
            // (Excel's own "(All items selected)" initial state for a brand-new slicer).
            CacheItems = BuildInitialCacheItems(ctx.Workbook, target.Value.PivotTable, headers[sourceFieldIndex])
        };
        ctx.Workbook.Slicers.Add(slicer);
        _addedSlicer = slicer;
        return new CommandOutcome(true, AffectedCells: [target.Value.PivotTable.TargetRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_addedSlicer is not null)
            ctx.Workbook.Slicers.Remove(_addedSlicer);
        _addedSlicer = null;
    }

    /// <summary>
    /// Seeds a freshly inserted pivot slicer's <see cref="SlicerModel.CacheItems"/> -- one entry per
    /// distinct value in the bound cache field's <see cref="PivotCacheFieldModel.SharedItems"/>, all
    /// selected -- so <see cref="SlicerItemResolver.ResolveAvailableItems"/> has something to resolve
    /// immediately, without requiring a save+reload round-trip first. Returns an empty list (matching
    /// the pre-fix behaviour) when the cache or field can't be resolved, or the field carries no shared
    /// items yet (e.g. an OLAP/external cache this codebase doesn't model shared items for).
    /// </summary>
    private static List<SlicerCacheItem> BuildInitialCacheItems(Workbook workbook, PivotTableModel pivotTable, string fieldName)
    {
        var cache = CommandGuards.FindPivotCache(workbook, pivotTable);
        var field = cache?.Fields.FirstOrDefault(candidate => string.Equals(candidate.Name, fieldName, StringComparison.OrdinalIgnoreCase));
        if (field?.SharedItems is not { Count: > 0 } sharedItems)
            return [];

        var items = new List<SlicerCacheItem>(sharedItems.Count);
        for (var index = 0; index < sharedItems.Count; index++)
            items.Add(new SlicerCacheItem(index, IsSelected: true));
        return items;
    }
}

/// <summary>Creates a workbook table slicer bound to a structured-table column.</summary>
public sealed class AddTableSlicerCommand : IWorkbookCommand
{
    private readonly string _slicerName;
    private readonly int _tableId;
    private readonly int _columnId;
    private SlicerModel? _addedSlicer;

    public AddTableSlicerCommand(string slicerName, int tableId, int columnId)
    {
        _slicerName = slicerName;
        _tableId = tableId;
        _columnId = columnId;
    }

    public string Label => "Insert Slicer";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (string.IsNullOrWhiteSpace(_slicerName))
            return new CommandOutcome(false, "Slicer name is required.");

        if (PivotTableSlicerCommandLookups.FindSlicer(ctx.Workbook, _slicerName.Trim()) is not null)
            return new CommandOutcome(false, "A slicer with that name already exists.");

        var source = PivotTableSlicerCommandLookups.FindSourceTable(ctx.Workbook, _tableId);
        if (source is null)
            return CommandGuards.RejectStructuredTableNotFound();

        var (sheet, table) = source.Value;
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UseAutoFilter) is { } protectedOutcome)
            return protectedOutcome;
        if (PivotTableSlicerTimelineCommandGuards.RejectIfEditObjectsBlocked(sheet) is { } objectProtectedOutcome)
            return objectProtectedOutcome;

        var columnOffset = PivotTableSlicerCommandLookups.FindTableColumnOffset(table, _columnId);
        if (columnOffset < 0)
            return PivotTableSlicerTimelineCommandGuards.ConnectedPivotTableFieldNotFound();

        var column = table.Columns[columnOffset];
        var slicer = new SlicerModel
        {
            Name = _slicerName.Trim(),
            CacheName = $"Slicer_{PivotTableSlicerTimelineCommandHelpers.SanitizeCacheName(_slicerName, "Slicer")}",
            SourceFieldName = column.Name,
            SourceSheetName = sheet.Name,
            SourceTableId = table.Id,
            SourceTableColumnId = column.Id,
            DrawingAnchor = PivotTableFloatingControlAnchor.CreateDefault(table.Range),
        };
        // A column that is already filtered by value opens the slicer with those items selected.
        if (table.FilterColumns.FirstOrDefault(column => column.ColumnId == columnOffset) is { Values.Count: > 0 } filter)
        {
            slicer.SelectedItems.AddRange(filter.Values);
            slicer.SelectionCaptured = true;
        }

        ctx.Workbook.Slicers.Add(slicer);
        _addedSlicer = slicer;
        return new CommandOutcome(true, AffectedCells: [table.Range.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_addedSlicer is not null)
            ctx.Workbook.Slicers.Remove(_addedSlicer);
        _addedSlicer = null;
    }
}

internal static class PivotTableFloatingControlAnchor
{
    private const uint DefaultWidthColumns = 3;
    private const uint DefaultHeightRows = 8;

    public static DrawingAnchorRange CreateDefault(PivotTableModel pivotTable) =>
        CreateDefault(pivotTable.TargetRange);

    public static DrawingAnchorRange CreateDefault(GridRange hostRange)
    {
        var fromColumn = hostRange.End.Col;
        var fromRow = hostRange.Start.Row > 0 ? hostRange.Start.Row - 1 : 0;

        return new DrawingAnchorRange(
            new DrawingAnchorPoint(fromColumn, 0, fromRow, 0),
            new DrawingAnchorPoint(fromColumn + DefaultWidthColumns, 0, fromRow + DefaultHeightRows, 0));
    }
}
