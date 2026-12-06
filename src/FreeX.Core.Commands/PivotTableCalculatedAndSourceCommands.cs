using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed class ConfigurePivotTableCalculatedItemsCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly string _pivotTableName;
    private readonly IReadOnlyList<PivotFieldModel> _rowFields;
    private readonly IReadOnlyList<PivotFieldModel> _columnFields;
    private readonly IReadOnlyList<PivotFieldModel> _pageFields;
    private readonly IReadOnlyList<PivotCalculatedFieldModel> _calculatedFields;
    private readonly IReadOnlyList<PivotCalculatedItemModel> _calculatedItems;
    private PivotCalculatedItemsStateSnapshot? _snapshot;
    private List<(CellAddress Address, Cell? Cell)>? _targetSnapshot;

    public ConfigurePivotTableCalculatedItemsCommand(
        SheetId sheetId,
        string pivotTableName,
        IReadOnlyList<PivotFieldModel> rowFields,
        IReadOnlyList<PivotFieldModel> columnFields,
        IReadOnlyList<PivotFieldModel> pageFields,
        IReadOnlyList<PivotCalculatedFieldModel> calculatedFields,
        IReadOnlyList<PivotCalculatedItemModel> calculatedItems)
    {
        _sheetId = sheetId;
        _pivotTableName = pivotTableName;
        _rowFields = rowFields;
        _columnFields = columnFields;
        _pageFields = pageFields;
        _calculatedFields = calculatedFields;
        _calculatedItems = calculatedItems;
    }

    public string Label => "Configure PivotTable Calculations";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UsePivotTableReports) is { } protectedOutcome)
            return protectedOutcome;

        if (!CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable))
            return CommandGuards.RejectPivotTableNotFound();

        var fieldCount = checked((int)pivotTable.SourceRange.ColCount);
        var cache = CommandGuards.FindPivotCache(ctx.Workbook, pivotTable);
        if (_rowFields.Concat(_columnFields).Concat(_pageFields)
                .Any(field => !IsLayoutFieldIndex(field.SourceFieldIndex, fieldCount, cache)) ||
            _calculatedItems.Any(item => item.SourceFieldIndex < 0 || item.SourceFieldIndex >= fieldCount))
        {
            return CommandGuards.RejectPivotTableFieldIndexOutsideSourceRange();
        }

        if (_calculatedFields.Any(field => string.IsNullOrWhiteSpace(field.Name) || string.IsNullOrWhiteSpace(field.Formula)) ||
            _calculatedItems.Any(item => string.IsNullOrWhiteSpace(item.Name) || string.IsNullOrWhiteSpace(item.Formula)))
        {
            return new CommandOutcome(false, "Calculated field and item names and formulas are required.");
        }

        _snapshot = PivotCalculatedItemsStateSnapshot.Capture(pivotTable);
        _targetSnapshot = AddPivotTableCommand.Snapshot(sheet, pivotTable.LastRenderedRange ?? pivotTable.TargetRange);

        PivotTableCommandCollections.Replace(pivotTable.RowFields, _rowFields);
        PivotTableCommandCollections.Replace(pivotTable.ColumnFields, _columnFields);
        PivotTableCommandCollections.Replace(pivotTable.PageFields, _pageFields);
        PivotTableCommandCollections.Replace(pivotTable.CalculatedFields, _calculatedFields);
        PivotTableCommandCollections.Replace(pivotTable.CalculatedItems, _calculatedItems);

        // R140-remediation-pivot-refresh-growth-guard-completeness: a calculated item/field can add a
        // new row/column item, which can grow the pivot's footprint past its previous render -- see
        // PivotTableRefreshService.GrowthGuard.cs.
        if (PivotTableCommandRefreshTransaction.RefreshGuarded(
                ctx.Workbook, sheet, pivotTable, _snapshot) is { } failure)
        {
            _snapshot = null;
            _targetSnapshot = null;
            return failure;
        }

        return new CommandOutcome(true, AffectedCells: [pivotTable.TargetRange.Start], IsNoOp: NothingChanged(sheet, pivotTable));
    }

    // A layout field is a source column, or an extra grouping field of the cache (a date level such as
    // "Years", or a manual group) that the refresh engine resolves like one.
    internal static bool IsLayoutFieldIndex(int index, int sourceFieldCount, PivotCacheModel? cache) =>
        index >= 0 &&
        (index < sourceFieldCount ||
         (cache is not null && index < cache.Fields.Count && PivotGroupFieldExpander.IsGroupField(cache.Fields[index], sourceFieldCount)));

    /// <summary>
    /// r256: re-applying the pivot configuration already in effect writes exactly what is already
    /// there -- the dialogs hand back the pivot's own current state as their default, so
    /// re-confirming one reaches Apply with every argument equal to current state. Without this the
    /// command still pushed an undo entry, and UndoRedoStack.Push clears the redo stack, destroying
    /// a real edit the user could have redone.
    ///
    /// <para>r219 left this family unfixed because deciding "no change" meant also proving the
    /// re-render was unnecessary, and guessing at that is how a guard suppresses a real edit. The
    /// POST-HOC form does not have to prove it: <c>_targetSnapshot</c> IS the block the re-render
    /// overwrote, so comparing it against the sheet afterwards observes what the re-render actually
    /// produced instead of predicting it. Together with the model comparison that is the whole of
    /// what Revert restores.</para>
    /// </summary>
    private bool NothingChanged(Sheet sheet, PivotTableModel pivotTable) =>
        _snapshot is not null
        && _snapshot.Matches(pivotTable)
        && PivotSnapshotComparison.RenderedCellsUnchanged(sheet, _targetSnapshot);

    public void Revert(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable);
        PivotTableCommandRefreshTransaction.Revert(
            ctx.Workbook,
            sheet,
            pivotTable,
            _targetSnapshot,
            _snapshot);
        _snapshot = null;
        _targetSnapshot = null;
    }

}

public sealed class ChangePivotTableSourceCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly string _pivotTableName;
    private readonly GridRange _sourceRange;
    private PivotSourceSnapshot? _snapshot;
    private List<(CellAddress Address, Cell? Cell)>? _targetSnapshot;

    public ChangePivotTableSourceCommand(SheetId sheetId, string pivotTableName, GridRange sourceRange)
    {
        _sheetId = sheetId;
        _pivotTableName = pivotTableName;
        _sourceRange = sourceRange;
    }

    public string Label => "Change PivotTable Data Source";

    private static void RemapMovedNonSourceFields(PivotTableModel pivotTable, IReadOnlyList<int> oldIndexes, int sourceFieldCount)
    {
        var map = new Dictionary<int, int>();
        for (var position = 0; position < oldIndexes.Count; position++)
        {
            if (oldIndexes[position] != sourceFieldCount + position)
                map[oldIndexes[position]] = sourceFieldCount + position;
        }

        if (map.Count == 0)
            return;

        foreach (var axis in new[] { pivotTable.RowFields, pivotTable.ColumnFields, pivotTable.PageFields })
        {
            for (var index = 0; index < axis.Count; index++)
            {
                if (map.TryGetValue(axis[index].SourceFieldIndex, out var moved))
                    axis[index] = axis[index] with { SourceFieldIndex = moved };
            }
        }
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (_sourceRange.ColCount == 0 || _sourceRange.RowCount < 2)
            return CommandGuards.RejectPivotTableSourceRangeRequiresHeaders();

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UsePivotTableReports) is { } protectedOutcome)
            return protectedOutcome;

        var sourceSheet = ctx.GetSheet(_sourceRange.Start.Sheet);
        if (!CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable))
            return CommandGuards.RejectPivotTableNotFound();

        var cache = CommandGuards.FindPivotCache(ctx.Workbook, pivotTable);
        var fieldCount = checked((int)_sourceRange.ColCount);
        if (pivotTable.RowFields.Concat(pivotTable.ColumnFields).Concat(pivotTable.PageFields)
                .Any(field => !ConfigurePivotTableCalculatedItemsCommand.IsLayoutFieldIndex(field.SourceFieldIndex, fieldCount, cache)) ||
            pivotTable.DataFields.Any(field => field.SourceFieldIndex < 0 || field.SourceFieldIndex >= fieldCount) ||
            pivotTable.CalculatedItems.Any(item => item.SourceFieldIndex < 0 || item.SourceFieldIndex >= fieldCount) ||
            cache?.CalculatedItems.Any(item => item.SourceFieldIndex < 0 || item.SourceFieldIndex >= fieldCount) == true)
        {
            return new CommandOutcome(false, "Existing PivotTable fields are outside the new source range.");
        }

        _snapshot = PivotSourceSnapshot.Capture(pivotTable, cache);
        _targetSnapshot = AddPivotTableCommand.Snapshot(sheet, pivotTable.LastRenderedRange ?? pivotTable.TargetRange);

        pivotTable.SourceRange = _sourceRange;
        if (cache is not null)
        {
            var headers = ReadHeaders(sourceSheet, _sourceRange);
            // Grouping fields (date levels, manual groups) follow the source columns, so a narrower or
            // wider source moves them; layout fields that point at them must move too.
            var oldNonSourceIndexes = Enumerable.Range(0, cache.Fields.Count)
                .Where(index => !cache.Fields[index].IsDatabaseField)
                .ToList();

            // R104-sibling: an explicit "Change Data Source" must always win over whatever the cache
            // was previously bound to -- including its table binding. Whether the NEW range happens to
            // be a live structured table's exact extent decides the new binding: a resolved table
            // reference always resolves to that table's exact range (see
            // PivotDataSourcePlanner/TryResolveReferenceRange), so this exact match is how the command
            // tells "redirected onto a table" apart from "redirected onto a plain range" -- and it fires
            // identically whether the OLD binding was a table or a plain range, and whether the NEW
            // table is the same table, a different table, or no table at all.
            var matchedTable = FindLiveTableByExactRange(sourceSheet, _sourceRange);
            var desiredType = matchedTable is not null ? PivotCacheSourceType.Table : PivotCacheSourceType.WorksheetRange;

            if (desiredType == cache.SourceType)
            {
                // No SourceType crossing needed -- mutate the existing cache in place, same as the
                // pre-fix command always did (so any external reference captured before Apply still
                // observes the update), but the fix always reconciles the table binding to the NEW
                // source too, instead of leaving a stale SourceTableName/SourceTableId behind.
                cache.SourceSheetName = sourceSheet.Name;
                cache.SourceReference = _sourceRange.ToString();
                cache.SourceTableName = matchedTable?.Name;
                cache.SourceTableId = matchedTable?.Id;
                // R116-commands-pivot-slicer-changesource: an explicit "Change Data Source" must
                // RECONCILE cache.Fields against the new headers the same way an ordinary refresh does
                // (PivotTableRefreshService.ReconcileCacheFields), not unconditionally rebuild every
                // field from scratch. A field whose name survives the source change keeps its existing
                // SharedItems order/index via PivotCacheFieldFactory.MergeFromSourceData -- a full
                // rebuild would renumber SharedItems purely based on the NEW source's row order, silently
                // corrupting a pivot-bound slicer's SlicerModel.CacheItems[].Index (a positional index
                // into SharedItems that Change Data Source never touches) even though the user's
                // selection didn't change. A header with no existing same-named field (a genuinely new
                // column) still gets a brand-new field built from scratch, same as before.
                var reconciledFields = PivotCacheFieldFactory.ReconcileFields(cache.Fields, headers, sourceSheet, _sourceRange);
                cache.Fields.Clear();
                cache.Fields.AddRange(reconciledFields);
            }
            else
            {
                // PivotCacheModel.SourceType is init-only (mirrors the OOXML cacheSource's fixed
                // shape), so crossing the table/range boundary can't be expressed by mutating the
                // existing cache -- build a replacement carrying the same CacheId and swap it into the
                // workbook's PivotCaches list.
                var redirectedCache = BuildRedirectedCache(cache, sourceSheet, _sourceRange, matchedTable, desiredType, headers);
                var cacheIndex = ctx.Workbook.PivotCaches.FindIndex(existing => existing.CacheId == cache.CacheId);
                if (cacheIndex >= 0)
                    ctx.Workbook.PivotCaches[cacheIndex] = redirectedCache;
            }

            RemapMovedNonSourceFields(pivotTable, oldNonSourceIndexes, headers.Count);
        }

        // R140-remediation-pivot-refresh-growth-guard-completeness: an explicit "Change Data Source" is
        // the sibling this file's own RefreshPivotTableCommand comment (above, R116-commands-pivot-
        // refresh-revert) already calls out as triggering the identical field-pruning mutation -- it is
        // just as capable of needing more rows/columns than the pivot's previous render occupied (a
        // wider/taller source range typically has MORE distinct row/column items, not fewer), so it
        // gets the same growth-conflict guard -- see PivotTableRefreshService.GrowthGuard.cs.
        var snapshot = _snapshot;
        var workbook = ctx.Workbook;
        if (PivotTableCommandRefreshTransaction.RefreshGuarded(
                workbook, sheet, pivotTable, () => snapshot!.Restore(pivotTable, workbook)) is { } failure)
        {
            _snapshot = null;
            _targetSnapshot = null;
            return failure;
        }
        // R134-commands-pivotchart-stale-datarange: "Change Data Source" can grow/shrink/relocate the
        // pivot's materialized output just like every other refresh-triggering mutation -- without this,
        // a PivotChart bound to this pivot table keeps rendering the cells the pivot occupied against the
        // OLD source, silently inconsistent with the pivot right next to it.
        return new CommandOutcome(
            true,
            AffectedCells: [pivotTable.TargetRange.Start],
            IsNoOp: NothingChanged(sheet, pivotTable, CommandGuards.FindPivotCache(ctx.Workbook, pivotTable)));
    }

    /// <summary>
    /// r264: re-pointing a pivot at the source range it already uses -- re-confirming the Change Data
    /// Source dialog without editing the reference, which is how a user checks what the source IS --
    /// writes back the same range and re-renders the same cells. Without this the command still
    /// pushed an undo entry, and UndoRedoStack.Push clears the redo stack, destroying a real edit the
    /// user could have redone.
    ///
    /// <para>POST-HOC over both snapshots: the source/cache state through
    /// <c>PivotSourceSnapshot.Matches</c>, and the rendered cell block. r231 held this command back
    /// because a comparison "would never fire while looking exactly like the ones that do work" --
    /// true of a content comparison against the live cache object, and not true of the captured
    /// fields beside it.</para>
    /// </summary>
    private bool NothingChanged(Sheet sheet, PivotTableModel pivotTable, PivotCacheModel? currentCache) =>
        _snapshot is not null
        && _snapshot.Matches(pivotTable, currentCache)
        && PivotSnapshotComparison.RenderedCellsUnchanged(sheet, _targetSnapshot);

    public void Revert(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable) && _snapshot is not null)
        {
            PivotTableRefreshService.ClearRenderedRange(sheet, pivotTable.LastRenderedRange);
            _snapshot.Restore(pivotTable, ctx.Workbook);
        }
        AddPivotTableCommand.Restore(sheet, _targetSnapshot);
        if (pivotTable is not null)
            PivotTableRefreshService.UpdateBoundPivotCharts(ctx.Workbook, sheet, pivotTable);
        _snapshot = null;
        _targetSnapshot = null;
    }

    /// <summary>
    /// A resolved table reference always yields that table's exact <see cref="StructuredTableModel.Range"/>
    /// (the dialogs/planner never carry a separate "this was a table" flag through to this command), so an
    /// exact range match against a live table on the source sheet is how a table-backed redirect is detected.
    /// </summary>
    private static StructuredTableModel? FindLiveTableByExactRange(Sheet sourceSheet, GridRange sourceRange)
    {
        foreach (var table in sourceSheet.StructuredTables)
        {
            if (table.Range.Equals(sourceRange))
                return table;
        }

        return null;
    }

    /// <summary>
    /// Builds the cache that should replace <paramref name="original"/> when an explicit "Change Data
    /// Source" crosses the table/range SourceType boundary (the only case that needs a whole new cache
    /// object, since SourceType is init-only). The table binding (SourceTableName/SourceTableId) always
    /// reflects the NEW source -- cleared entirely when <paramref name="matchedTable"/> is null
    /// (redirected to a plain range) and re-established from scratch when it is not (newly table-backed).
    /// Never carries the old table binding forward by accident.
    /// </summary>
    private static PivotCacheModel BuildRedirectedCache(
        PivotCacheModel original,
        Sheet sourceSheet,
        GridRange sourceRange,
        StructuredTableModel? matchedTable,
        PivotCacheSourceType desiredType,
        List<string> headers)
    {
        var redirected = PivotCacheScalarCopyFactory.Create(
            original,
            cacheId: original.CacheId,
            sourceType: desiredType,
            sourceSheetName: sourceSheet.Name,
            sourceReference: sourceRange.ToString(),
            sourceTableName: matchedTable?.Name,
            sourceTableId: matchedTable?.Id,
            packagePart: original.PackagePart);

        // R116-commands-pivot-slicer-changesource: same as the same-SourceType branch above --
        // RECONCILE against the ORIGINAL cache's fields (by name) via PivotCacheFieldFactory.
        // ReconcileFields rather than unconditionally rebuilding every field from scratch, so a field
        // that survives the SourceType crossing (e.g. redirecting a range-backed pivot onto a table
        // covering the same columns) keeps its existing SharedItems order/index -- a pivot-bound
        // slicer's SlicerModel.CacheItems[].Index must keep meaning what it always meant even when the
        // crossing forced a whole new PivotCacheModel object.
        redirected.Fields.AddRange(PivotCacheFieldFactory.ReconcileFields(original.Fields, headers, sourceSheet, sourceRange));
        redirected.CalculatedItems.AddRange(original.CalculatedItems);

        return redirected;
    }

    private static List<string> ReadHeaders(Sheet sheet, GridRange sourceRange)
    {
        var headers = new List<string>();
        for (var col = sourceRange.Start.Col; col <= sourceRange.End.Col; col++)
        {
            var value = sheet.GetValue(sourceRange.Start.Row, col);
            headers.Add(value is TextValue text && !string.IsNullOrWhiteSpace(text.Value)
                ? text.Value
                : $"Field{headers.Count + 1}");
        }

        return headers;
    }

    private sealed record PivotSourceSnapshot(
        GridRange SourceRange,
        GridRange? LastRenderedRange,
        PivotCacheModel? OriginalCache,
        PivotCacheSourceType? OriginalCacheSourceType,
        string? OriginalCacheSourceSheetName,
        string? OriginalCacheSourceReference,
        string? OriginalCacheSourceTableName,
        int? OriginalCacheSourceTableId,
        IReadOnlyList<PivotCacheFieldModel> OriginalCacheFields)
    {
        public static PivotSourceSnapshot Capture(PivotTableModel pivotTable, PivotCacheModel? cache) =>
            new(
                pivotTable.SourceRange,
                pivotTable.LastRenderedRange,
                cache,
                cache?.SourceType,
                cache?.SourceSheetName,
                cache?.SourceReference,
                cache?.SourceTableName,
                cache?.SourceTableId,
                cache?.Fields.ToList() ?? []);

        /// <summary>
        /// <summary>
        /// r264: true when everything Capture recorded still holds.
        ///
        /// <para>r231 declined to guard this command on the grounds that a comparison could not fire.
        /// The obstacle it named was real but narrower than it looked: <c>OriginalCache</c> is the
        /// LIVE cache object when Apply mutates in place, so comparing its CONTENT against itself is
        /// vacuous. Its identity is not: a source change that crosses the table/range boundary swaps
        /// in a replacement cache, and <c>ReferenceEquals</c> sees that. Every mutable field of the
        /// cache is captured separately here, so those carry the content half.</para>
        /// </summary>
        public bool Matches(PivotTableModel pivotTable, PivotCacheModel? currentCache) =>
            SourceRange == pivotTable.SourceRange
            && LastRenderedRange == pivotTable.LastRenderedRange
            && ReferenceEquals(OriginalCache, currentCache)
            && OriginalCacheSourceType == currentCache?.SourceType
            && string.Equals(OriginalCacheSourceSheetName, currentCache?.SourceSheetName, StringComparison.Ordinal)
            && string.Equals(OriginalCacheSourceReference, currentCache?.SourceReference, StringComparison.Ordinal)
            && string.Equals(OriginalCacheSourceTableName, currentCache?.SourceTableName, StringComparison.Ordinal)
            && OriginalCacheSourceTableId == currentCache?.SourceTableId
            && PivotSnapshotComparison.SameCacheFields(OriginalCacheFields, currentCache?.Fields.ToList() ?? []);

        /// Restores the exact prior cache state -- including SourceType (init-only, so it can only ever
        /// be restored by putting the untouched original object back, never by field assignment) and
        /// whether SourceTableId had been established yet (null) or was already pinned to a stable id (an
        /// int), which are two different states a naive field-by-field restore could conflate.
        ///
        /// If Apply mutated the cache in place (no SourceType crossing), <see cref="OriginalCache"/> is
        /// still the very same object currently sitting in <paramref name="workbook"/>'s PivotCaches --
        /// its SourceType is unchanged, so restoring its mutable fields in place here matches the
        /// pre-fix command's behavior (any external reference captured before Apply observes the revert
        /// too). If Apply instead swapped in a replacement cache to cross the table/range boundary, the
        /// CURRENT cache's SourceType differs from the captured one, and the only correct undo is putting
        /// the exact original object back.
        /// </summary>
        public void Restore(PivotTableModel pivotTable, Workbook workbook)
        {
            pivotTable.SourceRange = SourceRange;
            pivotTable.LastRenderedRange = LastRenderedRange;
            if (OriginalCache is null)
                return;

            var index = workbook.PivotCaches.FindIndex(existing => existing.CacheId == OriginalCache.CacheId);
            if (index < 0)
                return;

            if (workbook.PivotCaches[index].SourceType == OriginalCacheSourceType)
            {
                var current = workbook.PivotCaches[index];
                current.SourceSheetName = OriginalCacheSourceSheetName;
                current.SourceReference = OriginalCacheSourceReference;
                current.SourceTableName = OriginalCacheSourceTableName;
                current.SourceTableId = OriginalCacheSourceTableId;
                current.Fields.Clear();
                current.Fields.AddRange(OriginalCacheFields);
            }
            else
            {
                workbook.PivotCaches[index] = OriginalCache;
            }
        }
    }
}

