using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Excel's PivotTable "Group Field" for a date/time or number source field. A date field can be grouped by
/// several levels at once (e.g. Years + Quarters + Months). Like Excel, the source field keeps the finest
/// level and every coarser level becomes an extra cache field (not in the source data, fieldGroup base = the
/// source field) placed just before the source field in the same area. Grouping is cache-wide, as in Excel:
/// every pivot on the same cache sees the source field's new grouping. An empty level list ungroups.
/// </summary>
public sealed class GroupPivotFieldCommand : IWorkbookCommand
{
    /// <summary>Date levels from coarsest to finest; the order Excel nests them in.</summary>
    public static readonly IReadOnlyList<PivotFieldGrouping> DateLevelsCoarseToFine =
    [
        PivotFieldGrouping.Year,
        PivotFieldGrouping.Quarter,
        PivotFieldGrouping.Month,
        PivotFieldGrouping.Day,
        PivotFieldGrouping.Hour,
        PivotFieldGrouping.Minute,
        PivotFieldGrouping.Second,
    ];

    private readonly SheetId _sheetId;
    private readonly string _pivotTableName;
    private readonly int _sourceFieldIndex;
    private readonly IReadOnlyList<PivotFieldGrouping> _levels;
    private readonly double? _start;
    private readonly double? _end;
    private readonly double? _interval;
    private PivotCacheGroupingSnapshot? _snapshot;
    private List<(CellAddress Address, Cell? Cell)>? _targetSnapshot;

    public GroupPivotFieldCommand(
        SheetId sheetId,
        string pivotTableName,
        int sourceFieldIndex,
        IReadOnlyList<PivotFieldGrouping> levels,
        double? start = null,
        double? end = null,
        double? interval = null)
    {
        _sheetId = sheetId;
        _pivotTableName = pivotTableName;
        _sourceFieldIndex = sourceFieldIndex;
        _levels = levels.Where(level => level != PivotFieldGrouping.None).Distinct().ToList();
        _start = start;
        _end = end;
        _interval = interval;
    }

    public string Label => _levels.Count == 0 ? "Ungroup PivotTable Field" : "Group PivotTable Field";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UsePivotTableReports) is { } protectedOutcome)
            return protectedOutcome;

        if (!CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable))
            return CommandGuards.RejectPivotTableNotFound();

        var sourceFieldCount = checked((int)pivotTable.SourceRange.ColCount);
        if (_sourceFieldIndex < 0 || _sourceFieldIndex >= sourceFieldCount)
            return CommandGuards.RejectPivotTableFieldIndexOutsideSourceRange();

        if (_levels.Contains(PivotFieldGrouping.Discrete) ||
            (_levels.Contains(PivotFieldGrouping.NumberRange) && _levels.Count > 1))
        {
            return new CommandOutcome(false, "Group by a number range, or by one or more date levels.");
        }

        var cache = CommandGuards.FindPivotCache(ctx.Workbook, pivotTable);
        _snapshot = PivotCacheGroupingSnapshot.Capture(ctx.Workbook, pivotTable, cache);
        _targetSnapshot = AddPivotTableCommand.Snapshot(sheet, pivotTable.LastRenderedRange ?? pivotTable.TargetRange);

        if (cache is null)
            ApplyWithoutCache(pivotTable);
        else
            ApplyToCache(ctx.Workbook, pivotTable, cache, sourceFieldCount);

        var snapshot = _snapshot;
        if (PivotTableCommandRefreshTransaction.RefreshGuarded(
                ctx.Workbook, sheet, pivotTable, () => snapshot.Restore()) is { } failure)
        {
            _snapshot = null;
            _targetSnapshot = null;
            return failure;
        }

        return new CommandOutcome(
            true,
            AffectedCells: [pivotTable.TargetRange.Start],
            IsNoOp: _snapshot.Matches() && PivotSnapshotComparison.RenderedCellsUnchanged(sheet, _targetSnapshot));
    }

    public void Revert(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable);
        var snapshot = _snapshot;
        PivotTableCommandRefreshTransaction.Revert(
            ctx.Workbook,
            sheet,
            pivotTable,
            _targetSnapshot,
            snapshot is null ? null : _ => snapshot.Restore());
        _snapshot = null;
        _targetSnapshot = null;
    }

    private PivotFieldGrouping Finest =>
        _levels.Contains(PivotFieldGrouping.NumberRange)
            ? PivotFieldGrouping.NumberRange
            : DateLevelsCoarseToFine.LastOrDefault(level => _levels.Contains(level), PivotFieldGrouping.None);

    // A pivot with no cache (only possible for models built in code) keeps the old single-level behavior.
    private void ApplyWithoutCache(PivotTableModel pivotTable)
    {
        var finest = Finest;
        ReplaceAxisField(pivotTable, _sourceFieldIndex, field => WithGrouping(field, finest), appendIfMissing: true);
    }

    private void ApplyToCache(Workbook workbook, PivotTableModel pivotTable, PivotCacheModel cache, int sourceFieldCount)
    {
        // Drop this field's existing extra date levels (a manual "Group Selection" field is left alone).
        var stale = new HashSet<int>();
        for (var index = 0; index < cache.Fields.Count; index++)
        {
            var field = cache.Fields[index];
            if (field.IsGroupingField &&
                field.GroupBaseFieldIndex == _sourceFieldIndex &&
                field.Grouping != PivotFieldGrouping.Discrete)
            {
                stale.Add(index);
            }
        }

        // Remember where the levels sat so regrouping keeps them in place.
        var placement = FindPlacement(pivotTable, _sourceFieldIndex, stale);
        PivotCacheFieldRemover.Remove(workbook, cache, stale);

        var finest = Finest;
        var baseField = cache.Fields[_sourceFieldIndex];
        var keepsDiscreteParent = baseField.GroupParentFieldIndex is { } parent &&
            parent < cache.Fields.Count &&
            cache.Fields[parent].Grouping == PivotFieldGrouping.Discrete;
        cache.Fields[_sourceFieldIndex] = baseField with
        {
            Grouping = finest,
            GroupStart = finest == PivotFieldGrouping.None ? null : _start,
            GroupEnd = finest == PivotFieldGrouping.None ? null : _end,
            GroupInterval = finest == PivotFieldGrouping.NumberRange ? Math.Max(double.Epsilon, _interval ?? 1) : null,
            GroupStartDate = null,
            GroupEndDate = null,
            GroupItems = null,
            GroupParentFieldIndex = keepsDiscreteParent ? baseField.GroupParentFieldIndex : null,
        };

        // Coarser date levels become extra cache fields, chained fine -> coarse through "par".
        var coarserLevels = finest == PivotFieldGrouping.NumberRange
            ? []
            : DateLevelsCoarseToFine.Where(level => _levels.Contains(level) && level != finest).ToList();
        var levelIndexes = new List<int>(coarserLevels.Count);
        var usedNames = new HashSet<string>(cache.Fields.Select(field => field.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var level in coarserLevels)
        {
            levelIndexes.Add(cache.Fields.Count);
            cache.Fields.Add(new PivotCacheFieldModel(
                UniqueName(LevelName(level), usedNames),
                IsDatabaseField: false,
                Grouping: level,
                GroupStart: _start,
                GroupEnd: _end,
                GroupBaseFieldIndex: _sourceFieldIndex));
        }

        if (levelIndexes.Count > 0 && !keepsDiscreteParent)
        {
            // Finest (the source field) -> next coarser -> ... -> coarsest.
            var chain = new List<int> { _sourceFieldIndex };
            chain.AddRange(Enumerable.Reverse(levelIndexes));
            for (var link = 0; link < chain.Count - 1; link++)
                cache.Fields[chain[link]] = cache.Fields[chain[link]] with { GroupParentFieldIndex = chain[link + 1] };
        }

        // Grouping lives on the cache, so every pivot on it sees the source field's new grouping.
        foreach (var pivot in PivotCacheFieldRemover.PivotsOnCache(workbook, cache))
        {
            ReplaceAxisField(pivot, _sourceFieldIndex, field => WithGrouping(field, finest), appendIfMissing: ReferenceEquals(pivot, pivotTable));
        }

        // The new levels go just before the source field, coarsest first, like Excel.
        var (axis, position) = placement ?? LocateAxisField(pivotTable, _sourceFieldIndex);
        if (axis is null)
            return;

        var newFields = coarserLevels
            .Select((level, offset) => new PivotFieldModel(levelIndexes[offset], Grouping: level, GroupStart: _start, GroupEnd: _end))
            .ToList();
        axis.InsertRange(Math.Clamp(position, 0, axis.Count), newFields);
    }

    private PivotFieldModel WithGrouping(PivotFieldModel field, PivotFieldGrouping finest) =>
        field with
        {
            Grouping = finest,
            GroupStart = finest == PivotFieldGrouping.None ? null : _start,
            GroupEnd = finest == PivotFieldGrouping.None ? null : _end,
            GroupInterval = finest == PivotFieldGrouping.NumberRange ? Math.Max(double.Epsilon, _interval ?? 1) : null,
            // Item selections were made against the old buckets' labels.
            SelectedItem = field.Grouping == finest ? field.SelectedItem : null,
            SelectedItems = field.Grouping == finest ? field.SelectedItems : null,
        };

    private static void ReplaceAxisField(
        PivotTableModel pivotTable,
        int sourceFieldIndex,
        Func<PivotFieldModel, PivotFieldModel> update,
        bool appendIfMissing)
    {
        var found = false;
        foreach (var axis in new[] { pivotTable.RowFields, pivotTable.ColumnFields, pivotTable.PageFields })
        {
            for (var index = 0; index < axis.Count; index++)
            {
                if (axis[index].SourceFieldIndex != sourceFieldIndex)
                    continue;

                axis[index] = update(axis[index]);
                found = true;
            }
        }

        if (!found && appendIfMissing)
            pivotTable.RowFields.Add(update(new PivotFieldModel(sourceFieldIndex)));
    }

    // Where the first of the source field's levels (or the field itself) sits, measured after the stale
    // levels are removed, so regrouping inserts the new levels at the same spot.
    private static (List<PivotFieldModel>? Axis, int Position)? FindPlacement(
        PivotTableModel pivotTable,
        int sourceFieldIndex,
        HashSet<int> staleIndexes)
    {
        foreach (var axis in new[] { pivotTable.RowFields, pivotTable.ColumnFields, pivotTable.PageFields })
        {
            var kept = 0;
            for (var index = 0; index < axis.Count; index++)
            {
                var fieldIndex = axis[index].SourceFieldIndex;
                if (fieldIndex == sourceFieldIndex || staleIndexes.Contains(fieldIndex))
                    return (axis, kept);
                kept++;
            }
        }

        return null;
    }

    private static (List<PivotFieldModel>? Axis, int Position) LocateAxisField(PivotTableModel pivotTable, int sourceFieldIndex)
    {
        foreach (var axis in new[] { pivotTable.RowFields, pivotTable.ColumnFields, pivotTable.PageFields })
        {
            var position = axis.FindIndex(field => field.SourceFieldIndex == sourceFieldIndex);
            if (position >= 0)
                return (axis, position);
        }

        return (null, 0);
    }

    internal static string LevelName(PivotFieldGrouping level) =>
        level switch
        {
            PivotFieldGrouping.Year => "Years",
            PivotFieldGrouping.Quarter => "Quarters",
            PivotFieldGrouping.Month => "Months",
            PivotFieldGrouping.Day => "Days",
            PivotFieldGrouping.Hour => "Hours",
            PivotFieldGrouping.Minute => "Minutes",
            PivotFieldGrouping.Second => "Seconds",
            _ => "Group"
        };

    // Excel appends a number when a field name is taken ("Years2").
    internal static string UniqueName(string name, HashSet<string> usedNames)
    {
        var candidate = name;
        for (var suffix = 2; !usedNames.Add(candidate); suffix++)
            candidate = name + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return candidate;
    }
}

/// <summary>
/// Removes extra (non-source) cache fields and shifts every field reference in the pivots on that cache
/// so they keep pointing at the same fields. References to a removed field are dropped.
/// </summary>
internal static class PivotCacheFieldRemover
{
    public static IEnumerable<PivotTableModel> PivotsOnCache(Workbook workbook, PivotCacheModel cache) =>
        workbook.Sheets
            .SelectMany(sheet => sheet.PivotTables)
            .Where(pivot => pivot.CacheId == cache.CacheId);

    public static void Remove(Workbook workbook, PivotCacheModel cache, IReadOnlySet<int> removed)
    {
        if (removed.Count == 0)
            return;

        var map = new Dictionary<int, int>();
        var next = 0;
        for (var index = 0; index < cache.Fields.Count; index++)
        {
            if (!removed.Contains(index))
                map[index] = next++;
        }

        int? Remap(int? index) => index is { } value && map.TryGetValue(value, out var mapped) ? mapped : null;
        int RemapOrSelf(int index) => index < 0 ? index : map.GetValueOrDefault(index, -1);

        var kept = new List<PivotCacheFieldModel>();
        for (var index = 0; index < cache.Fields.Count; index++)
        {
            if (removed.Contains(index))
                continue;

            var field = cache.Fields[index];
            kept.Add(field with
            {
                GroupBaseFieldIndex = Remap(field.GroupBaseFieldIndex),
                GroupParentFieldIndex = Remap(field.GroupParentFieldIndex),
            });
        }

        cache.Fields.Clear();
        cache.Fields.AddRange(kept);
        for (var index = 0; index < cache.CalculatedItems.Count; index++)
            cache.CalculatedItems[index] = cache.CalculatedItems[index] with { SourceFieldIndex = RemapOrSelf(cache.CalculatedItems[index].SourceFieldIndex) };
        cache.CalculatedItems.RemoveAll(item => item.SourceFieldIndex < 0);

        foreach (var pivot in PivotsOnCache(workbook, cache))
        {
            foreach (var axis in new[] { pivot.RowFields, pivot.ColumnFields, pivot.PageFields })
            {
                for (var index = axis.Count - 1; index >= 0; index--)
                {
                    var mapped = RemapOrSelf(axis[index].SourceFieldIndex);
                    if (mapped < 0)
                        axis.RemoveAt(index);
                    else
                        axis[index] = axis[index] with { SourceFieldIndex = mapped };
                }
            }

            for (var index = pivot.DataFields.Count - 1; index >= 0; index--)
            {
                var field = pivot.DataFields[index];
                if (field.CalculatedFieldName is null && field.SourceFieldIndex >= 0 && RemapOrSelf(field.SourceFieldIndex) < 0)
                {
                    pivot.DataFields.RemoveAt(index);
                    continue;
                }

                pivot.DataFields[index] = field with
                {
                    SourceFieldIndex = field.CalculatedFieldName is null ? RemapOrSelf(field.SourceFieldIndex) : field.SourceFieldIndex,
                    BaseFieldIndex = Remap(field.BaseFieldIndex),
                };
            }

            RemapList(pivot.CalculatedItems, item => item.SourceFieldIndex, (item, value) => item with { SourceFieldIndex = value }, RemapOrSelf);
            RemapList(pivot.LabelFilters, filter => filter.SourceFieldIndex, (filter, value) => filter with { SourceFieldIndex = value }, RemapOrSelf);
            RemapList(pivot.Sorts, sort => sort.FieldIndex, (sort, value) => sort with { FieldIndex = value }, RemapOrSelf);
            for (var index = pivot.ValueFilters.Count - 1; index >= 0; index--)
            {
                var filter = pivot.ValueFilters[index];
                if (filter.SourceFieldIndex is not { } fieldIndex)
                    continue;
                var mapped = RemapOrSelf(fieldIndex);
                if (mapped < 0)
                    pivot.ValueFilters.RemoveAt(index);
                else
                    pivot.ValueFilters[index] = filter with { SourceFieldIndex = mapped };
            }
        }
    }

    private static void RemapList<T>(List<T> items, Func<T, int> get, Func<T, int, T> set, Func<int, int> remap)
    {
        for (var index = items.Count - 1; index >= 0; index--)
        {
            var mapped = remap(get(items[index]));
            if (mapped < 0 && get(items[index]) >= 0)
                items.RemoveAt(index);
            else
                items[index] = set(items[index], mapped);
        }
    }
}

/// <summary>
/// Undo state for a grouping change: the cache's field list plus the full field layout of every pivot on
/// that cache (removing a grouping field shifts indexes in all of them).
/// </summary>
internal sealed class PivotCacheGroupingSnapshot
{
    private readonly PivotCacheModel? _cache;
    private readonly List<PivotCacheFieldModel> _cacheFields;
    private readonly List<PivotCalculatedItemModel> _cacheCalculatedItems;
    private readonly List<(PivotTableModel Pivot, PivotLayoutState State)> _pivots;

    private PivotCacheGroupingSnapshot(
        PivotCacheModel? cache,
        List<PivotCacheFieldModel> cacheFields,
        List<PivotCalculatedItemModel> cacheCalculatedItems,
        List<(PivotTableModel Pivot, PivotLayoutState State)> pivots)
    {
        _cache = cache;
        _cacheFields = cacheFields;
        _cacheCalculatedItems = cacheCalculatedItems;
        _pivots = pivots;
    }

    public static PivotCacheGroupingSnapshot Capture(Workbook workbook, PivotTableModel pivotTable, PivotCacheModel? cache)
    {
        var pivots = cache is null
            ? [pivotTable]
            : PivotCacheFieldRemover.PivotsOnCache(workbook, cache).Append(pivotTable).Distinct().ToList();
        return new PivotCacheGroupingSnapshot(
            cache,
            cache?.Fields.ToList() ?? [],
            cache?.CalculatedItems.ToList() ?? [],
            pivots.Select(pivot => (pivot, PivotLayoutState.Capture(pivot))).ToList());
    }

    public bool Matches() =>
        (_cache is null || (_cache.Fields.SequenceEqual(_cacheFields) && _cache.CalculatedItems.SequenceEqual(_cacheCalculatedItems))) &&
        _pivots.All(entry => entry.State.Matches(entry.Pivot));

    public void Restore()
    {
        if (_cache is not null)
        {
            PivotTableCommandCollections.Replace(_cache.Fields, _cacheFields);
            PivotTableCommandCollections.Replace(_cache.CalculatedItems, _cacheCalculatedItems);
        }

        foreach (var (pivot, state) in _pivots)
            state.Restore(pivot);
    }

    private sealed record PivotLayoutState(
        List<PivotFieldModel> RowFields,
        List<PivotFieldModel> ColumnFields,
        List<PivotFieldModel> PageFields,
        List<PivotDataFieldModel> DataFields,
        List<PivotCalculatedItemModel> CalculatedItems,
        List<PivotLabelFilterModel> LabelFilters,
        List<PivotValueFilterModel> ValueFilters,
        List<PivotSortModel> Sorts)
    {
        public static PivotLayoutState Capture(PivotTableModel pivot) =>
            new(
                pivot.RowFields.ToList(),
                pivot.ColumnFields.ToList(),
                pivot.PageFields.ToList(),
                pivot.DataFields.ToList(),
                pivot.CalculatedItems.ToList(),
                pivot.LabelFilters.ToList(),
                pivot.ValueFilters.ToList(),
                pivot.Sorts.ToList());

        public bool Matches(PivotTableModel pivot) =>
            pivot.RowFields.SequenceEqual(RowFields) &&
            pivot.ColumnFields.SequenceEqual(ColumnFields) &&
            pivot.PageFields.SequenceEqual(PageFields) &&
            pivot.DataFields.SequenceEqual(DataFields) &&
            pivot.CalculatedItems.SequenceEqual(CalculatedItems) &&
            pivot.LabelFilters.SequenceEqual(LabelFilters) &&
            pivot.ValueFilters.SequenceEqual(ValueFilters) &&
            pivot.Sorts.SequenceEqual(Sorts);

        public void Restore(PivotTableModel pivot)
        {
            PivotTableCommandCollections.Replace(pivot.RowFields, RowFields);
            PivotTableCommandCollections.Replace(pivot.ColumnFields, ColumnFields);
            PivotTableCommandCollections.Replace(pivot.PageFields, PageFields);
            PivotTableCommandCollections.Replace(pivot.DataFields, DataFields);
            PivotTableCommandCollections.Replace(pivot.CalculatedItems, CalculatedItems);
            PivotTableCommandCollections.Replace(pivot.LabelFilters, LabelFilters);
            PivotTableCommandCollections.Replace(pivot.ValueFilters, ValueFilters);
            PivotTableCommandCollections.Replace(pivot.Sorts, Sorts);
        }
    }
}

/// <summary>
/// Excel's PivotTable "Group Selection" for items of a text (or any) field, and "Ungroup" of such a group.
/// Like Excel, the first manual group on field "Region" adds a cache field "Region2" (not in the source data,
/// fieldGroup base = Region, discretePr mapping every Region item to a group) placed just before Region.
/// Selected items join a new group named "Group1", "Group2", ...; every other item is its own one-item group.
/// </summary>
public sealed class GroupPivotItemsCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly string _pivotTableName;
    private readonly int _sourceFieldIndex;
    private readonly IReadOnlyList<string> _items;
    private readonly bool _ungroup;
    private PivotCacheGroupingSnapshot? _snapshot;
    private List<(CellAddress Address, Cell? Cell)>? _targetSnapshot;

    /// <param name="sourceFieldIndex">
    /// Grouping: the source field whose items are grouped. Ungrouping: the manual group field (e.g.
    /// "Region2") whose groups named in <paramref name="items"/> are dissolved.
    /// </param>
    /// <param name="items">The item captions as shown in the pivot (grouping) or the group names (ungrouping).</param>
    public GroupPivotItemsCommand(SheetId sheetId, string pivotTableName, int sourceFieldIndex, IReadOnlyList<string> items, bool ungroup = false)
    {
        _sheetId = sheetId;
        _pivotTableName = pivotTableName;
        _sourceFieldIndex = sourceFieldIndex;
        _items = items.Where(item => item is not null).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        _ungroup = ungroup;
    }

    public string Label => _ungroup ? "Ungroup PivotTable Items" : "Group PivotTable Items";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UsePivotTableReports) is { } protectedOutcome)
            return protectedOutcome;

        if (!CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable))
            return CommandGuards.RejectPivotTableNotFound();

        var cache = CommandGuards.FindPivotCache(ctx.Workbook, pivotTable);
        if (cache is null || _sourceFieldIndex < 0 || _sourceFieldIndex >= cache.Fields.Count)
            return CommandGuards.RejectPivotTableFieldIndexOutsideSourceRange();
        if (_items.Count == 0)
            return new CommandOutcome(false, "Select the items to group.");

        _snapshot = PivotCacheGroupingSnapshot.Capture(ctx.Workbook, pivotTable, cache);
        _targetSnapshot = AddPivotTableCommand.Snapshot(sheet, pivotTable.LastRenderedRange ?? pivotTable.TargetRange);

        var error = _ungroup
            ? Ungroup(ctx.Workbook, cache)
            : Group(pivotTable, cache);
        if (error is not null)
        {
            _snapshot.Restore();
            _snapshot = null;
            _targetSnapshot = null;
            return new CommandOutcome(false, error);
        }

        var snapshot = _snapshot;
        if (PivotTableCommandRefreshTransaction.RefreshGuarded(
                ctx.Workbook, sheet, pivotTable, () => snapshot.Restore()) is { } failure)
        {
            _snapshot = null;
            _targetSnapshot = null;
            return failure;
        }

        return new CommandOutcome(
            true,
            AffectedCells: [pivotTable.TargetRange.Start],
            IsNoOp: _snapshot.Matches() && PivotSnapshotComparison.RenderedCellsUnchanged(sheet, _targetSnapshot));
    }

    public void Revert(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable);
        var snapshot = _snapshot;
        PivotTableCommandRefreshTransaction.Revert(
            ctx.Workbook,
            sheet,
            pivotTable,
            _targetSnapshot,
            snapshot is null ? null : _ => snapshot.Restore());
        _snapshot = null;
        _targetSnapshot = null;
    }

    private string? Group(PivotTableModel pivotTable, PivotCacheModel cache)
    {
        var baseField = cache.Fields[_sourceFieldIndex];
        if (!baseField.IsDatabaseField)
            return "Only items of a source field can be grouped.";
        if (baseField.SharedItems is not { Count: > 0 } sharedItems)
            return "This field has no items to group.";

        var captions = sharedItems
            .Select((raw, index) => PivotSharedItemCaptionResolver.Resolve(raw, ItemKind(baseField, index), baseField))
            .ToList();
        var selected = new HashSet<int>();
        for (var index = 0; index < captions.Count; index++)
        {
            if (_items.Contains(captions[index], StringComparer.CurrentCultureIgnoreCase) ||
                _items.Contains(sharedItems[index], StringComparer.CurrentCultureIgnoreCase))
            {
                selected.Add(index);
            }
        }

        if (selected.Count == 0)
            return "None of the selected items belong to this field.";

        var groupFieldIndex = FindDiscreteGroupField(cache, _sourceFieldIndex);
        List<string> groupItems;
        List<int> map;
        if (groupFieldIndex is { } existing)
        {
            groupItems = (cache.Fields[existing].GroupItems ?? []).ToList();
            map = (cache.Fields[existing].DiscreteGroupMap ?? []).ToList();
        }
        else
        {
            groupItems = [];
            map = [];
        }

        // Items added to the source since the last grouping are their own groups.
        for (var index = map.Count; index < captions.Count; index++)
        {
            map.Add(groupItems.Count);
            groupItems.Add(captions[index]);
        }

        var groupName = NextGroupName(groupItems);
        groupItems.Add(groupName);
        foreach (var index in selected)
            map[index] = groupItems.Count - 1;
        (groupItems, map) = Compact(groupItems, map);

        if (groupFieldIndex is { } existingIndex)
        {
            cache.Fields[existingIndex] = cache.Fields[existingIndex] with { GroupItems = groupItems, DiscreteGroupMap = map };
            return null;
        }

        var usedNames = new HashSet<string>(cache.Fields.Select(field => field.Name), StringComparer.OrdinalIgnoreCase);
        var newIndex = cache.Fields.Count;
        cache.Fields.Add(new PivotCacheFieldModel(
            GroupPivotFieldCommand.UniqueName(baseField.Name + "2", usedNames),
            IsDatabaseField: false,
            Grouping: PivotFieldGrouping.Discrete,
            GroupItems: groupItems,
            GroupBaseFieldIndex: _sourceFieldIndex,
            DiscreteGroupMap: map));

        // Link the base field to its new parent group (par). A field that already has a parent, such as a
        // date field with coarser levels, keeps its existing chain.
        if (cache.Fields[_sourceFieldIndex].GroupParentFieldIndex is null)
            cache.Fields[_sourceFieldIndex] = cache.Fields[_sourceFieldIndex] with { GroupParentFieldIndex = newIndex };

        foreach (var axis in new[] { pivotTable.RowFields, pivotTable.ColumnFields, pivotTable.PageFields })
        {
            var position = axis.FindIndex(field => field.SourceFieldIndex == _sourceFieldIndex);
            if (position >= 0)
            {
                axis.Insert(position, new PivotFieldModel(newIndex, Grouping: PivotFieldGrouping.Discrete));
                return null;
            }
        }

        pivotTable.RowFields.Add(new PivotFieldModel(newIndex, Grouping: PivotFieldGrouping.Discrete));
        return null;
    }

    private string? Ungroup(Workbook workbook, PivotCacheModel cache)
    {
        var field = cache.Fields[_sourceFieldIndex];
        if (field.Grouping != PivotFieldGrouping.Discrete || field.GroupBaseFieldIndex is not { } baseIndex)
            return "Select a group to ungroup.";

        var baseField = cache.Fields[baseIndex];
        var sharedItems = baseField.SharedItems ?? [];
        var groupItems = (field.GroupItems ?? []).ToList();
        var map = (field.DiscreteGroupMap ?? []).ToList();
        var dissolved = groupItems
            .Select((label, index) => (label, index))
            .Where(entry => _items.Contains(entry.label, StringComparer.CurrentCultureIgnoreCase))
            .Select(entry => entry.index)
            .ToHashSet();
        if (dissolved.Count == 0)
            return "None of the selected items is a group.";

        for (var index = 0; index < map.Count; index++)
        {
            if (!dissolved.Contains(map[index]))
                continue;

            map[index] = groupItems.Count;
            groupItems.Add(index < sharedItems.Count
                ? PivotSharedItemCaptionResolver.Resolve(sharedItems[index], ItemKind(baseField, index), baseField)
                : string.Empty);
        }

        (groupItems, map) = Compact(groupItems, map);
        var anyGroupLeft = map.GroupBy(groupIndex => groupIndex).Any(group => group.Count() > 1);
        if (anyGroupLeft)
        {
            cache.Fields[_sourceFieldIndex] = field with { GroupItems = groupItems, DiscreteGroupMap = map };
            return null;
        }

        // No real group left: Excel removes the group field altogether.
        if (cache.Fields[baseIndex].GroupParentFieldIndex == _sourceFieldIndex)
            cache.Fields[baseIndex] = cache.Fields[baseIndex] with { GroupParentFieldIndex = null };
        PivotCacheFieldRemover.Remove(workbook, cache, new HashSet<int> { _sourceFieldIndex });
        return null;
    }

    internal static int? FindDiscreteGroupField(PivotCacheModel cache, int baseIndex)
    {
        for (var index = 0; index < cache.Fields.Count; index++)
        {
            var field = cache.Fields[index];
            if (field.Grouping == PivotFieldGrouping.Discrete && field.GroupBaseFieldIndex == baseIndex)
                return index;
        }

        return null;
    }

    private static char? ItemKind(PivotCacheFieldModel field, int index) =>
        field.SharedItemKinds is { } kinds && index < kinds.Count ? kinds[index] : null;

    private static string NextGroupName(IReadOnlyCollection<string> existing)
    {
        for (var number = 1; ; number++)
        {
            var candidate = "Group" + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!existing.Contains(candidate, StringComparer.CurrentCultureIgnoreCase))
                return candidate;
        }
    }

    // Drops group labels no item maps to any more, keeping the rest in order.
    private static (List<string> GroupItems, List<int> Map) Compact(List<string> groupItems, List<int> map)
    {
        var used = map.Where(index => index >= 0 && index < groupItems.Count).ToHashSet();
        var remap = new Dictionary<int, int>();
        var compacted = new List<string>();
        for (var index = 0; index < groupItems.Count; index++)
        {
            if (!used.Contains(index))
                continue;
            remap[index] = compacted.Count;
            compacted.Add(groupItems[index]);
        }

        return (compacted, map.Select(index => remap.GetValueOrDefault(index, 0)).ToList());
    }
}
