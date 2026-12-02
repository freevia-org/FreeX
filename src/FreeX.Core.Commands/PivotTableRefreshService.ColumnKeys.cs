using System.Globalization;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public static partial class PivotTableRefreshService
{
    private static void WriteColumnHeader(
        Sheet sheet,
        uint startRow,
        uint outputColumn,
        PivotKey columnKey,
        PivotDataFieldModel dataField,
        bool singleDataField)
    {
        for (var level = 0; level < columnKey.Values.Count; level++)
        {
            var caption = columnKey.Values[level];
            if (!singleDataField && level == columnKey.Values.Count - 1)
                caption = $"{caption} {dataField.Name}";
            SetPivotCell(sheet, new CellAddress(sheet.Id, startRow + (uint)level, outputColumn), new TextValue(caption));
        }
    }

    private static bool ColumnKeyMatches(
        IReadOnlyList<ScalarValue> row,
        IReadOnlyList<PivotFieldModel> columnFields,
        PivotKey columnKey)
    {
        if (columnFields.Count != columnKey.Values.Count)
            return false;

        for (var index = 0; index < columnFields.Count; index++)
        {
            var field = columnFields[index];
            if (!string.Equals(
                    GroupKeyText(row[field.SourceFieldIndex], field),
                    columnKey.Values[index],
                    StringComparison.CurrentCultureIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static PivotKey BuildColumnKey(
        IReadOnlyList<ScalarValue> row,
        IReadOnlyList<PivotFieldModel> columnFields) =>
        new(columnFields.Select(field => GroupKeyText(row[field.SourceFieldIndex], field)).ToArray());

    private static PivotColumnRowMap BuildColumnRowsByKey(
        IEnumerable<IReadOnlyList<ScalarValue>> rows,
        IReadOnlyList<PivotFieldModel> columnFields)
    {
        var rowCapacity = rows is ICollection<IReadOnlyList<ScalarValue>> collection ? collection.Count : 0;
        var map = new PivotColumnRowMap { FieldCount = columnFields.Count };
        if (columnFields.Count == 1)
        {
            BuildSingleColumnRowsByKey(rows, columnFields[0], map, rowCapacity);
            return map;
        }

        foreach (var row in rows)
        {
            var key = BuildColumnKey(row, columnFields);
            if (!map.RowsByKey.TryGetValue(key, out var keyRows))
            {
                keyRows = [];
                map.RowsByKey.Add(key, keyRows);
            }

            keyRows.Add(row);
        }

        return map;
    }

    private static void BuildSingleColumnRowsByKey(
        IEnumerable<IReadOnlyList<ScalarValue>> rows,
        PivotFieldModel columnField,
        PivotColumnRowMap map,
        int rowCapacity)
    {
        var bucketCapacity = rowCapacity == 0 ? 0 : Math.Min(rowCapacity, 1024);
        var buckets = new Dictionary<string, PivotColumnBucket>(
            bucketCapacity,
            StringComparer.CurrentCultureIgnoreCase);

        foreach (var row in rows)
        {
            var keyText = GroupKeyText(row[columnField.SourceFieldIndex], columnField);
            if (!buckets.TryGetValue(keyText, out var bucket))
            {
                var key = new PivotKey([keyText]);
                var keyRows = new List<IReadOnlyList<ScalarValue>>();
                bucket = new PivotColumnBucket(key, keyRows);
                buckets.Add(keyText, bucket);
                map.RowsByKey.Add(key, keyRows);
            }

            bucket.Rows.Add(row);
        }
    }

    private static IReadOnlyList<IReadOnlyList<ScalarValue>> RowsForColumnKey(
        PivotColumnRowMap rowsByColumnKey,
        PivotKey columnKey) =>
        rowsByColumnKey.RowsByKey.TryGetValue(columnKey, out var exactRows)
            ? exactRows
            : RowsForColumnPrefix(rowsByColumnKey, columnKey);

    private static IReadOnlyList<IReadOnlyList<ScalarValue>> RowsForColumnPrefix(
        PivotColumnRowMap rowsByColumnKey,
        PivotKey prefix)
    {
        if (prefix.Values.Count == 0 || prefix.Values.Count >= rowsByColumnKey.FieldCount)
            return Array.Empty<IReadOnlyList<ScalarValue>>();

        var rows = new List<IReadOnlyList<ScalarValue>>();
        foreach (var (key, keyRows) in rowsByColumnKey.RowsByKey)
        {
            if (KeyStartsWith(key, prefix))
                rows.AddRange(keyRows);
        }
        return rows;
    }

    private static bool KeyStartsWith(PivotKey key, PivotKey prefix)
    {
        if (key.Values.Count < prefix.Values.Count)
            return false;
        for (var index = 0; index < prefix.Values.Count; index++)
        {
            if (!string.Equals(key.Values[index], prefix.Values[index], StringComparison.CurrentCultureIgnoreCase))
                return false;
        }
        return true;
    }

    private static IReadOnlyList<IReadOnlyList<ScalarValue>> RowsForColumnKeys(
        PivotColumnRowMap rowsByColumnKey,
        IReadOnlyList<PivotKey> columnKeys,
        IReadOnlyList<IReadOnlyList<ScalarValue>> allRows)
    {
        if (ColumnKeysCoverAllRows(rowsByColumnKey, columnKeys))
            return allRows;

        var visibleRowSet = new HashSet<IReadOnlyList<ScalarValue>>();
        foreach (var columnKey in columnKeys)
        {
            foreach (var row in RowsForColumnKey(rowsByColumnKey, columnKey))
                visibleRowSet.Add(row);
        }

        var visibleRows = new List<IReadOnlyList<ScalarValue>>(visibleRowSet.Count);
        foreach (var row in allRows)
        {
            if (visibleRowSet.Contains(row))
                visibleRows.Add(row);
        }

        return visibleRows;
    }

    private static bool ColumnKeysCoverAllRows(
        PivotColumnRowMap rowsByColumnKey,
        IReadOnlyList<PivotKey> columnKeys)
    {
        if (columnKeys.Count != rowsByColumnKey.RowsByKey.Count)
            return false;

        foreach (var columnKey in columnKeys)
        {
            if (!rowsByColumnKey.RowsByKey.ContainsKey(columnKey))
                return false;
        }

        return true;
    }

    private static List<PivotKey> BuildColumnKeys(
        Workbook workbook,
        PivotTableModel pivotTable,
        IReadOnlyList<IReadOnlyList<ScalarValue>> rows,
        IReadOnlyList<PivotFieldModel> columnFields,
        PivotColumnRowMap? rowsByColumnKey = null)
    {
        var keys = rowsByColumnKey is null
            ? rows
                .Select(row => BuildColumnKey(row, columnFields))
                .Distinct()
                .ToList()
            : rowsByColumnKey.RowsByKey.Keys.ToList();

        if (!pivotTable.ShowItemsWithNoDataOnColumns || columnFields.Count == 0)
            return keys.Order(PivotKeyComparer.Instance).ToList();

        var itemSets = columnFields
            .Select(field => GetFieldItemsWithNoData(workbook, pivotTable, rows, field))
            .ToList();
        foreach (var key in BuildMissingKeyCombinations(itemSets, keys))
            keys.Add(key);

        return keys.Order(PivotKeyComparer.Instance).ToList();
    }

    /// <summary>
    /// Replaces the visible descendants of collapsed column items with one parent key. The key
    /// retains only its visible hierarchy prefix; row maps resolve that prefix to all underlying
    /// source rows so aggregations and totals continue to use the original data.
    /// </summary>
    private static List<PivotKey> ProjectCollapsedColumnKeys(
        Workbook workbook,
        PivotTableModel pivotTable,
        IReadOnlyList<PivotFieldModel> columnFields,
        IReadOnlyList<PivotKey> columnKeys)
    {
        if (columnFields.Count < 2)
            return columnKeys.ToList();

        var cache = CommandGuards.FindPivotCache(workbook, pivotTable);
        if (cache is null)
            return columnKeys.ToList();

        var collapsedItems = new List<(int Level, string Label)>();
        for (var level = 0; level < columnFields.Count - 1; level++)
        {
            var field = columnFields[level];
            if (field.ItemStates is not { Count: > 0 } states ||
                field.SourceFieldIndex < 0 || field.SourceFieldIndex >= cache.Fields.Count)
                continue;

            var cacheField = cache.Fields[field.SourceFieldIndex];
            if (cacheField.SharedItems is not { } sharedItems)
                continue;

            var kinds = cacheField.SharedItemKinds;
            foreach (var state in states)
            {
                if (state.Expanded != false || state.ItemIndex < 0 || state.ItemIndex >= sharedItems.Count)
                    continue;

                var kind = kinds is not null && state.ItemIndex < kinds.Count ? kinds[state.ItemIndex] : (char?)null;
                var value = ParseSharedItemScalarValue(sharedItems[state.ItemIndex], kind, cacheField);
                var label = GroupKeyText(value, field);
                if (!collapsedItems.Any(item => item.Level == level &&
                    string.Equals(item.Label, label, StringComparison.CurrentCultureIgnoreCase)))
                    collapsedItems.Add((level, label));
            }
        }

        if (collapsedItems.Count == 0)
            return columnKeys.ToList();

        var projected = new List<PivotKey>(columnKeys.Count);
        var seen = new HashSet<PivotKey>();
        foreach (var key in columnKeys)
        {
            var collapse = collapsedItems
                .Where(item => item.Level < key.Values.Count &&
                    string.Equals(key.Values[item.Level], item.Label, StringComparison.CurrentCultureIgnoreCase))
                .OrderBy(item => item.Level)
                .Select(item => ((int Level, string Label)?)item)
                .FirstOrDefault();
            var projectedKey = collapse is { } item
                ? new PivotKey(key.Values.Take(item.Level + 1).ToArray())
                : key;
            if (seen.Add(projectedKey))
                projected.Add(projectedKey);
        }

        return projected;
    }

    internal static List<IGrouping<PivotKey, IReadOnlyList<ScalarValue>>> BuildRowGroups(
        Workbook workbook,
        PivotTableModel pivotTable,
        IReadOnlyList<IReadOnlyList<ScalarValue>> rows,
        IReadOnlyList<PivotFieldModel> rowFields)
    {
        var groups = rows
            .GroupBy(row => new PivotKey(rowFields.Select(field => GroupKeyText(row[field.SourceFieldIndex], field)).ToArray()))
            .Select(group => (IGrouping<PivotKey, IReadOnlyList<ScalarValue>>)new PivotRowGroup(group.Key, group.ToList()))
            .ToList();

        if (!pivotTable.ShowItemsWithNoDataOnRows || rowFields.Count == 0)
            return groups.OrderBy(group => group.Key, PivotKeyComparer.Instance).ToList();

        var itemSets = rowFields
            .Select(field => GetFieldItemsWithNoData(workbook, pivotTable, rows, field))
            .ToList();
        foreach (var key in BuildMissingKeyCombinations(itemSets, groups.Select(group => group.Key)))
            groups.Add(new PivotRowGroup(key, []));

        return groups.OrderBy(group => group.Key, PivotKeyComparer.Instance).ToList();
    }

    /// <summary>
    /// Projects collapsed row items into one display group while keeping their source rows intact.
    /// Filtering, sorting, subtotals and grand totals continue to use the logical groups; only the
    /// row emitters consume this projection. An absent <c>d</c> flag means expanded, and
    /// <c>HideDetails</c> is intentionally independent.
    /// </summary>
    private static List<IGrouping<PivotKey, IReadOnlyList<ScalarValue>>> ProjectCollapsedRowGroups(
        Workbook workbook,
        PivotTableModel pivotTable,
        IReadOnlyList<PivotFieldModel> rowFields,
        IReadOnlyList<IGrouping<PivotKey, IReadOnlyList<ScalarValue>>> groups)
    {
        if (rowFields.Count < 2)
            return groups.ToList();

        var cache = CommandGuards.FindPivotCache(workbook, pivotTable);
        if (cache is null)
            return groups.ToList();

        var collapsedItems = new List<(int Level, string Label)>();
        for (var level = 0; level < rowFields.Count - 1; level++)
        {
            var field = rowFields[level];
            if (field.ItemStates is not { Count: > 0 } itemStates ||
                field.SourceFieldIndex < 0 || field.SourceFieldIndex >= cache.Fields.Count)
                continue;

            var cacheField = cache.Fields[field.SourceFieldIndex];
            if (cacheField.SharedItems is not { } sharedItems)
                continue;

            var kinds = cacheField.SharedItemKinds;
            foreach (var state in itemStates)
            {
                if (state.Expanded != false || state.ItemIndex < 0 || state.ItemIndex >= sharedItems.Count)
                    continue;

                var kind = kinds is not null && state.ItemIndex < kinds.Count ? kinds[state.ItemIndex] : (char?)null;
                var value = ParseSharedItemScalarValue(sharedItems[state.ItemIndex], kind, cacheField);
                var label = GroupKeyText(value, field);
                if (!collapsedItems.Any(item => item.Level == level &&
                    string.Equals(item.Label, label, StringComparison.CurrentCultureIgnoreCase)))
                    collapsedItems.Add((level, label));
            }
        }

        if (collapsedItems.Count == 0)
            return groups.ToList();

        var projected = new List<PivotRowGroup>();
        var collapsedByPrefix = new Dictionary<(int Level, PivotKey Prefix), PivotRowGroup>();
        foreach (var group in groups)
        {
            var collapse = collapsedItems
                .Where(item => item.Level < group.Key.Values.Count &&
                    string.Equals(group.Key.Values[item.Level], item.Label, StringComparison.CurrentCultureIgnoreCase))
                .OrderBy(item => item.Level)
                .Select(item => ((int Level, string Label)?)item)
                .FirstOrDefault();
            if (collapse is null)
            {
                projected.Add(new PivotRowGroup(group.Key, group.ToList()));
                continue;
            }

            var collapseDepth = collapse.Value.Level;
            var prefixValues = group.Key.Values.Take(collapseDepth + 1).ToList();
            var prefix = new PivotKey(prefixValues);
            var projectedKeyValues = prefixValues
                .Concat(Enumerable.Repeat(string.Empty, rowFields.Count - prefixValues.Count))
                .ToArray();
            var projectedKey = new PivotKey(projectedKeyValues);
            var bucketKey = (collapseDepth, prefix);
            if (collapsedByPrefix.TryGetValue(bucketKey, out var existing))
            {
                existing.AddRows(group);
                continue;
            }

            var summary = new PivotRowGroup(projectedKey, group.ToList(), collapseDepth);
            collapsedByPrefix.Add(bucketKey, summary);
            projected.Add(summary);
        }

        return projected.Cast<IGrouping<PivotKey, IReadOnlyList<ScalarValue>>>().ToList();
    }

    private static bool IsCollapsedRowSubtotalKey(
        PivotKey key,
        IReadOnlyList<IGrouping<PivotKey, IReadOnlyList<ScalarValue>>> displayGroups)
    {
        foreach (var group in displayGroups.OfType<PivotRowGroup>())
        {
            if (group.CollapsedAtDepth is not { } depth || key.Values.Count < depth + 1)
                continue;

            if (key.Values.Take(depth + 1).SequenceEqual(
                    group.Key.Values.Take(depth + 1),
                    StringComparer.CurrentCultureIgnoreCase))
                return true;
        }

        return false;
    }

    private static IReadOnlyList<string> GetFieldItemsWithNoData(
        Workbook workbook,
        PivotTableModel pivotTable,
        IReadOnlyList<IReadOnlyList<ScalarValue>> rows,
        PivotFieldModel field)
    {
        var items = new List<string>();
        var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var cache = CommandGuards.FindPivotCache(workbook, pivotTable);
        var cacheField = cache is not null &&
            field.SourceFieldIndex >= 0 &&
            field.SourceFieldIndex < cache.Fields.Count
                ? cache.Fields[field.SourceFieldIndex]
                : null;

        if (cacheField?.SharedItems is { Count: > 0 } sharedItems)
        {
            var kinds = cacheField.SharedItemKinds;
            for (var index = 0; index < sharedItems.Count; index++)
            {
                var raw = sharedItems[index];
                if (string.IsNullOrEmpty(raw))
                    continue;

                var kind = kinds is not null && index < kinds.Count ? kinds[index] : (char?)null;
                // The cache's shared items are raw, UNGROUPED values (e.g. a <d v=.../> ISO date
                // string, untouched by locale or grouping). Project each one through the same
                // GroupKeyText transform the real row/column labels go through -- otherwise a
                // grouped field's no-data injection contributes the raw cache value ("2026-01-
                // 05T00:00:00") as its own phantom label alongside the real group label
                // ("2026-01") it should have merged into.
                var value = ParseSharedItemScalarValue(raw, kind, cacheField);
                var item = GroupKeyText(value, field);
                if (!string.IsNullOrEmpty(item) && seen.Add(item))
                    items.Add(item);
            }
        }

        foreach (var item in rows.Select(row => GroupKeyText(row[field.SourceFieldIndex], field)))
        {
            if (seen.Add(item))
                items.Add(item);
        }

        return items;
    }

    /// <summary>Resolves an OOXML cache item index to the same visible label used by row grouping.</summary>
    public static bool TryResolveSharedItemDisplayLabel(
        Workbook workbook,
        PivotTableModel pivotTable,
        PivotFieldModel field,
        int itemIndex,
        out string label)
    {
        label = string.Empty;
        var cache = CommandGuards.FindPivotCache(workbook, pivotTable);
        if (cache is null || field.SourceFieldIndex < 0 || field.SourceFieldIndex >= cache.Fields.Count)
            return false;

        var cacheField = cache.Fields[field.SourceFieldIndex];
        if (cacheField.SharedItems is not { } sharedItems || itemIndex < 0 || itemIndex >= sharedItems.Count)
            return false;

        var kinds = cacheField.SharedItemKinds;
        var kind = kinds is not null && itemIndex < kinds.Count ? kinds[itemIndex] : (char?)null;
        var value = ParseSharedItemScalarValue(sharedItems[itemIndex], kind, cacheField);
        label = GroupKeyText(value, field);
        return true;
    }

    /// <summary>
    /// Reparses a raw pivot-cache shared-item attribute string back into the typed
    /// <see cref="ScalarValue"/> it originally represented, so it can be run through the same
    /// <see cref="GroupKeyText(ScalarValue, PivotFieldModel)"/> grouping transform a live cell value
    /// goes through. Mirrors <see cref="SlicerItemResolver"/>'s kind-detection (element kind first,
    /// falling back to the cache field's Contains* flags for items saved before FreeX started
    /// recording per-item kinds).
    /// </summary>
    // r577: internal rather than private so R577_CommandsNonFiniteParseTests can drive it directly.
    // It is the only door a pivot-cache shared item takes into a typed ScalarValue, and the finite
    // guard below is what keeps a NumberValue from being minted non-finite.
    internal static ScalarValue ParseSharedItemScalarValue(string raw, char? kind, PivotCacheFieldModel cacheField)
    {
        var isDateKind = kind == 'd' ||
            (kind is null && cacheField.ContainsDate && !cacheField.ContainsString && !cacheField.ContainsNumber);
        if (isDateKind)
        {
            return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? DateTimeValue.FromDateTime(date)
                : new TextValue(raw);
        }

        var isNumberKind = kind == 'n' ||
            (kind is null && cacheField.ContainsNumber && !cacheField.ContainsString && !cacheField.ContainsDate);
        if (isNumberKind)
        {
            // r577: IsFinite -- raw is a pivot-cache shared item read straight out of the file, and
            // NumberStyles.Float accepts both "NaN"/"Infinity" and an overflowing magnitude, so
            // this line could mint a NumberValue that is not a number. A cell value may not be
            // non-finite (r562, r563, r569, r576); an unreadable item stays the text it was.
            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                && double.IsFinite(number)
                ? new NumberValue(number)
                : new TextValue(raw);
        }

        if (kind == 'b' && bool.TryParse(raw, out var boolValue))
            return new BoolValue(boolValue);

        return new TextValue(raw);
    }

    private static IEnumerable<PivotKey> BuildKeyCombinations(IReadOnlyList<IReadOnlyList<string>> itemSets)
    {
        if (itemSets.Count == 0 || itemSets.Any(items => items.Count == 0))
            yield break;

        var values = new string[itemSets.Count];
        foreach (var key in BuildKeyCombinations(itemSets, values, 0))
            yield return key;
    }

    private static IEnumerable<PivotKey> BuildMissingKeyCombinations(
        IReadOnlyList<IReadOnlyList<string>> itemSets,
        IEnumerable<PivotKey> existingKeys)
    {
        var seen = new HashSet<PivotKey>(existingKeys);
        foreach (var key in BuildKeyCombinations(itemSets))
        {
            if (seen.Add(key))
                yield return key;
        }
    }

    private static IEnumerable<PivotKey> BuildKeyCombinations(
        IReadOnlyList<IReadOnlyList<string>> itemSets,
        string[] values,
        int depth)
    {
        if (depth == itemSets.Count)
        {
            yield return new PivotKey(values.ToArray());
            yield break;
        }

        foreach (var item in itemSets[depth])
        {
            values[depth] = item;
            foreach (var key in BuildKeyCombinations(itemSets, values, depth + 1))
                yield return key;
        }
    }

    private sealed class PivotRowGroup(
        PivotKey key,
        List<IReadOnlyList<ScalarValue>> rows,
        int? collapsedAtDepth = null)
        : IGrouping<PivotKey, IReadOnlyList<ScalarValue>>
    {
        public PivotKey Key { get; } = key;
        public int? CollapsedAtDepth { get; } = collapsedAtDepth;
        public int VisibleFieldCount => CollapsedAtDepth is { } depth ? depth + 1 : Key.Values.Count;

        public void AddRows(IEnumerable<IReadOnlyList<ScalarValue>> additionalRows) => rows.AddRange(additionalRows);

        public IEnumerator<IReadOnlyList<ScalarValue>> GetEnumerator() => rows.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class PivotColumnRowMap
    {
        public int FieldCount { get; init; }

        public Dictionary<PivotKey, List<IReadOnlyList<ScalarValue>>> RowsByKey { get; } = [];
    }

    private sealed class PivotColumnBucket(PivotKey key, List<IReadOnlyList<ScalarValue>> rows)
    {
        public PivotKey Key { get; } = key;

        public List<IReadOnlyList<ScalarValue>> Rows { get; } = rows;
    }
}
