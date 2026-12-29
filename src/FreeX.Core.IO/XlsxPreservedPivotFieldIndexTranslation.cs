using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// A pivot's field references in a saved file (rowFields x, colFields x, pageFields fld, dataFields
/// fld, sorts, filters) are indexes into its cache's cacheFields. FreeX binds a pivot field to its
/// source column instead: after a column is inserted or deleted inside the source,
/// RowColumnShiftHelpers moves each binding with its column. Excel does not touch the cache when that
/// happens; it keeps the cache's fields and only widens the source reference, so in the file a field
/// still names the same cacheField. When FreeX saves a loaded pivot whose cache it has not rebuilt,
/// each binding is therefore written as the cacheField that has its column's header, as Excel does:
/// with Region, Product and Sales on columns A to C and a column inserted at B, Product stays
/// cacheField 1, not 2, which is Sales.
/// <para>
/// A save keeps the file's cache fields, so after FreeX refreshed such a pivot (its cache now lists
/// the fields in column order, with the inserted column added) the bindings are matched with the
/// file's fields by name the same way, and the cache's fields are put in the file's order for the
/// step so per-item settings are read from the right field.
/// </para>
/// </summary>
internal static class XlsxPreservedPivotFieldIndexTranslation
{
    /// <summary>
    /// Rewrites <paramref name="pivot"/>'s bindings to the preserved cache's field indexes for the
    /// duration of a save step and puts them back when disposed. Does nothing when the bindings
    /// already line up with the cache, or when any bound field can't be matched by name.
    /// </summary>
    public static IDisposable? Apply(Workbook workbook, PivotTableModel pivot, PivotCacheModel? cache, XElement? cacheDefinitionRoot)
    {
        if (cache is null || cacheDefinitionRoot is null)
            return null;

        var plan = BuildMap(workbook, pivot, cache, cacheDefinitionRoot);
        if (plan is null)
            return null;

        var (map, fileOrderedCacheFields) = plan.Value;
        var restore = new Bindings(pivot, cache);
        if (fileOrderedCacheFields is not null)
        {
            cache.Fields.Clear();
            cache.Fields.AddRange(fileOrderedCacheFields);
        }

        int Remap(int index) => index < 0 ? index : map[index];

        Replace(pivot.RowFields, field => field with { SourceFieldIndex = Remap(field.SourceFieldIndex) });
        Replace(pivot.ColumnFields, field => field with { SourceFieldIndex = Remap(field.SourceFieldIndex) });
        Replace(pivot.PageFields, field => field with { SourceFieldIndex = Remap(field.SourceFieldIndex) });
        Replace(pivot.DataFields, field => field with { SourceFieldIndex = Remap(field.SourceFieldIndex) });
        Replace(pivot.CalculatedItems, item => item with { SourceFieldIndex = Remap(item.SourceFieldIndex) });
        Replace(pivot.LabelFilters, filter => filter with { SourceFieldIndex = Remap(filter.SourceFieldIndex) });
        Replace(pivot.ValueFilters, filter => filter.SourceFieldIndex is { } index ? filter with { SourceFieldIndex = Remap(index) } : filter);
        Replace(pivot.Sorts, sort => sort with { FieldIndex = Remap(sort.FieldIndex) });
        return restore;
    }

    private static (Dictionary<int, int> Map, List<PivotCacheFieldModel>? FileOrderedCacheFields)? BuildMap(Workbook workbook, PivotTableModel pivot, PivotCacheModel cache, XElement root)
    {
        var ns = root.Name.Namespace;
        var fileFields = root.Element(ns + "cacheFields")?.Elements(ns + "cacheField")
            .Select(field => (
                Name: field.Attribute("name")?.Value ?? "",
                IsDatabaseField: field.Attribute("databaseField")?.Value is not ("0" or "false")))
            .ToList();
        if (fileFields is null || fileFields.Count == 0)
            return null;

        var databaseFieldCount = fileFields.TakeWhile(field => field.IsDatabaseField).Count();

        // While FreeX's cache is still the file's, a binding names a source column: match it by the
        // column's header. Once FreeX has rebuilt the cache, a binding names one of its fields.
        var cacheIsTheFiles = cache.Fields.Count == fileFields.Count &&
            cache.Fields.Select((field, index) => string.Equals(field.Name, fileFields[index].Name, StringComparison.Ordinal)).All(same => same);
        List<string> names;
        if (cacheIsTheFiles)
        {
            var sourceRange = pivot.SourceRange;
            var sheet = workbook.GetSheet(sourceRange.Start.Sheet);
            if (sheet is null || sourceRange.End.Col < sourceRange.Start.Col)
                return null;

            names = [];
            for (var col = sourceRange.Start.Col; col <= sourceRange.End.Col; col++)
            {
                var value = sheet.GetValue(sourceRange.Start.Row, col);
                names.Add(value is TextValue text && !string.IsNullOrWhiteSpace(text.Value) ? text.Value : "");
            }
        }
        else
        {
            names = cache.Fields.TakeWhile(field => field.IsDatabaseField).Select(field => field.Name).ToList();
        }

        if (names.Count == databaseFieldCount &&
            names.Select((name, index) => string.Equals(name, fileFields[index].Name, StringComparison.Ordinal)).All(same => same))
        {
            return null;
        }

        var headers = names;
        var map = new Dictionary<int, int>();
        var claimed = new bool[databaseFieldCount];
        for (var index = 0; index < headers.Count; index++)
        {
            var header = headers[index];
            if (header.Length == 0)
                continue;

            var match = index < databaseFieldCount && !claimed[index] &&
                string.Equals(fileFields[index].Name, header, StringComparison.Ordinal)
                    ? index
                    : Enumerable.Range(0, databaseFieldCount).FirstOrDefault(
                        candidate => !claimed[candidate] && string.Equals(fileFields[candidate].Name, header, StringComparison.Ordinal),
                        -1);
            if (match < 0)
                continue;

            claimed[match] = true;
            map[index] = match;
        }

        // Grouping and calculated fields follow the source columns in both orders.
        for (var extra = 0; databaseFieldCount + extra < fileFields.Count; extra++)
            map[headers.Count + extra] = databaseFieldCount + extra;

        if (!BoundIndexes(pivot).All(map.ContainsKey))
            return null;
        if (cacheIsTheFiles)
            return (map, null);

        // Every file field needs its FreeX field, and FreeX's extra fields (the inserted column)
        // must not be in use: the file's cache has no place for them.
        var fileOrdered = new PivotCacheFieldModel?[fileFields.Count];
        foreach (var (modelIndex, fileIndex) in map)
        {
            if (modelIndex >= cache.Fields.Count)
                return null;
            fileOrdered[fileIndex] = cache.Fields[modelIndex];
        }

        return fileOrdered.All(field => field is not null) ? (map, fileOrdered.Select(field => field!).ToList()) : null;
    }

    private static IEnumerable<int> BoundIndexes(PivotTableModel pivot) =>
        pivot.RowFields.Select(field => field.SourceFieldIndex)
            .Concat(pivot.ColumnFields.Select(field => field.SourceFieldIndex))
            .Concat(pivot.PageFields.Select(field => field.SourceFieldIndex))
            .Concat(pivot.DataFields.Select(field => field.SourceFieldIndex))
            .Concat(pivot.CalculatedItems.Select(item => item.SourceFieldIndex))
            .Concat(pivot.LabelFilters.Select(filter => filter.SourceFieldIndex))
            .Concat(pivot.ValueFilters.Where(filter => filter.SourceFieldIndex is not null).Select(filter => filter.SourceFieldIndex!.Value))
            .Concat(pivot.Sorts.Select(sort => sort.FieldIndex))
            .Where(index => index >= 0);

    private static void Replace<T>(List<T> items, Func<T, T> remap)
    {
        for (var index = 0; index < items.Count; index++)
            items[index] = remap(items[index]);
    }

    private sealed class Bindings(PivotTableModel pivot, PivotCacheModel cache) : IDisposable
    {
        private readonly List<PivotCacheFieldModel> _cacheFields = [.. cache.Fields];
        private readonly List<PivotFieldModel> _rows = [.. pivot.RowFields];
        private readonly List<PivotFieldModel> _columns = [.. pivot.ColumnFields];
        private readonly List<PivotFieldModel> _pages = [.. pivot.PageFields];
        private readonly List<PivotDataFieldModel> _data = [.. pivot.DataFields];
        private readonly List<PivotCalculatedItemModel> _calculatedItems = [.. pivot.CalculatedItems];
        private readonly List<PivotLabelFilterModel> _labelFilters = [.. pivot.LabelFilters];
        private readonly List<PivotValueFilterModel> _valueFilters = [.. pivot.ValueFilters];
        private readonly List<PivotSortModel> _sorts = [.. pivot.Sorts];

        public void Dispose()
        {
            Put(pivot.RowFields, _rows);
            Put(pivot.ColumnFields, _columns);
            Put(pivot.PageFields, _pages);
            Put(pivot.DataFields, _data);
            Put(pivot.CalculatedItems, _calculatedItems);
            Put(pivot.LabelFilters, _labelFilters);
            Put(pivot.ValueFilters, _valueFilters);
            Put(pivot.Sorts, _sorts);
            Put(cache.Fields, _cacheFields);
        }

        private static void Put<T>(List<T> target, List<T> saved)
        {
            target.Clear();
            target.AddRange(saved);
        }
    }
}
