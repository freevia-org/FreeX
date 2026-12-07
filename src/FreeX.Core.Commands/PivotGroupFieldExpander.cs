using System.Globalization;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Excel stores multi-level date grouping (Years + Quarters + Months ...) and manual "Group Selection" as
/// extra pivot-cache fields that are not in the source data (databaseField="0", fieldGroup base=N). Such a
/// field sits at a cache index past the source columns, and pivot fields refer to it by that index.
/// This helper extends each source row with one column per cache field past the source columns, so every
/// <c>row[field.SourceFieldIndex]</c> lookup in the refresh engine works unchanged:
/// <list type="bullet">
/// <item>a date/number grouping field carries its base field's raw value (the pivot field's own
/// <see cref="PivotFieldModel.Grouping"/> then buckets it, e.g. by year);</item>
/// <item>a manual (discrete) grouping field carries its group's label;</item>
/// <item>any other non-source field (a calculated field) carries a blank.</item>
/// </list>
/// </summary>
internal sealed class PivotGroupFieldExpander
{
    private readonly int _sourceFieldCount;
    private readonly Func<IReadOnlyList<ScalarValue>, ScalarValue>[] _extraColumns;

    private PivotGroupFieldExpander(int sourceFieldCount, Func<IReadOnlyList<ScalarValue>, ScalarValue>[] extraColumns, IReadOnlyList<string> headers)
    {
        _sourceFieldCount = sourceFieldCount;
        _extraColumns = extraColumns;
        Headers = headers;
    }

    /// <summary>Source headers followed by the names of the extra cache fields.</summary>
    public IReadOnlyList<string> Headers { get; }

    public bool HasExtraFields => _extraColumns.Length > 0;

    /// <summary>
    /// Null when the cache has no grouping field past the source columns (the common case), so callers can
    /// skip the per-row copy entirely.
    /// </summary>
    public static PivotGroupFieldExpander? Create(PivotCacheModel? cache, IReadOnlyList<string> sourceHeaders)
    {
        if (cache is null || cache.Fields.Count <= sourceHeaders.Count)
            return null;

        var hasGroupField = false;
        for (var index = sourceHeaders.Count; index < cache.Fields.Count; index++)
        {
            if (IsGroupField(cache.Fields[index], sourceHeaders.Count))
            {
                hasGroupField = true;
                break;
            }
        }

        if (!hasGroupField)
            return null;

        var headers = sourceHeaders.ToList();
        var extraColumns = new List<Func<IReadOnlyList<ScalarValue>, ScalarValue>>();
        for (var index = sourceHeaders.Count; index < cache.Fields.Count; index++)
        {
            var field = cache.Fields[index];
            headers.Add(string.IsNullOrWhiteSpace(field.Name) ? $"Field{index + 1}" : field.Name);
            extraColumns.Add(CreateColumn(cache, field, sourceHeaders.Count));
        }

        return new PivotGroupFieldExpander(sourceHeaders.Count, extraColumns.ToArray(), headers);
    }

    public static bool IsGroupField(PivotCacheFieldModel field, int sourceFieldCount) =>
        !field.IsDatabaseField &&
        field.GroupBaseFieldIndex is { } baseIndex &&
        baseIndex >= 0 &&
        baseIndex < sourceFieldCount;

    public IReadOnlyList<ScalarValue> Extend(IReadOnlyList<ScalarValue> sourceRow)
    {
        var values = new ScalarValue[_sourceFieldCount + _extraColumns.Length];
        for (var index = 0; index < _sourceFieldCount; index++)
            values[index] = index < sourceRow.Count ? sourceRow[index] : BlankValue.Instance;
        for (var index = 0; index < _extraColumns.Length; index++)
            values[_sourceFieldCount + index] = _extraColumns[index](sourceRow);
        return values;
    }

    private static Func<IReadOnlyList<ScalarValue>, ScalarValue> CreateColumn(
        PivotCacheModel cache,
        PivotCacheFieldModel field,
        int sourceFieldCount)
    {
        if (!IsGroupField(field, sourceFieldCount))
            return static _ => BlankValue.Instance;

        var baseIndex = field.GroupBaseFieldIndex!.Value;
        if (field.Grouping != PivotFieldGrouping.Discrete)
            return row => baseIndex < row.Count ? row[baseIndex] : BlankValue.Instance;

        var baseItems = cache.Fields[baseIndex].SharedItems ?? [];
        var groupItems = field.GroupItems ?? [];
        var map = field.DiscreteGroupMap ?? [];
        var lookup = new DiscreteGroupLookup(baseItems, groupItems, map);
        return row => lookup.Resolve(baseIndex < row.Count ? row[baseIndex] : BlankValue.Instance);
    }

    /// <summary>
    /// Maps a source value to the label of the manual group it belongs to. Items Excel never assigned (new
    /// data after grouping) form their own one-item group, which Excel labels with the item itself.
    /// </summary>
    private sealed class DiscreteGroupLookup
    {
        private readonly Dictionary<string, string> _byText = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<double, string> _byNumber = [];
        private readonly Dictionary<DateTime, string> _byDate = [];

        public DiscreteGroupLookup(IReadOnlyList<string> baseItems, IReadOnlyList<string> groupItems, IReadOnlyList<int> map)
        {
            for (var index = 0; index < baseItems.Count && index < map.Count; index++)
            {
                var groupIndex = map[index];
                if (groupIndex < 0 || groupIndex >= groupItems.Count)
                    continue;

                var raw = baseItems[index];
                var label = groupItems[groupIndex];
                _byText.TryAdd(raw, label);
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                    _byNumber.TryAdd(number, label);
                if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    _byDate.TryAdd(date, label);
            }
        }

        public ScalarValue Resolve(ScalarValue value)
        {
            string? label = value switch
            {
                TextValue text => _byText.GetValueOrDefault(text.Value),
                NumberValue number => _byNumber.GetValueOrDefault(number.Value),
                DateTimeValue date => _byDate.GetValueOrDefault(date.ToDateTime()),
                BoolValue boolean => _byText.GetValueOrDefault(boolean.Value ? "1" : "0") ?? _byText.GetValueOrDefault(boolean.Value ? "TRUE" : "FALSE"),
                _ => null
            };

            return label is null ? value : new TextValue(label);
        }
    }
}
