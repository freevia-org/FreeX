namespace FreeX.App.Presentation.Charts;

/// <summary>One category node in a Sunburst ring, with leaf-point identity retained for styling.</summary>
public readonly record struct SunburstRingNode(
    string Label,
    double Value,
    int PointIndex,
    int PaletteIndex,
    bool IsAggregate);

/// <summary>
/// Builds the ordered nodes for each Sunburst depth. Parent values are the sum of their child
/// values; leaf nodes retain their source point index so point formatting remains attached to the
/// original worksheet row.
/// </summary>
public static class SunburstHierarchyPlanner
{
    public static IReadOnlyList<IReadOnlyList<SunburstRingNode>> BuildRings(
        IReadOnlyList<double?> values,
        IReadOnlyList<IReadOnlyList<string>> categoryLevels,
        IReadOnlyList<string> fallbackCategories)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(categoryLevels);
        ArgumentNullException.ThrowIfNull(fallbackCategories);

        IReadOnlyList<IReadOnlyList<string>> levels = categoryLevels.Count > 0
            ? categoryLevels
            : new[] { fallbackCategories };
        if (levels.Count == 0)
            levels = new IReadOnlyList<string>[] { Array.Empty<string>() };

        var rows = new List<int>(values.Count);
        for (var index = 0; index < values.Count; index++)
        {
            if (values[index] is { } value && double.IsFinite(value) && value > 0)
                rows.Add(index);
        }

        var rings = Enumerable.Range(0, levels.Count)
            .Select(_ => new List<SunburstRingNode>())
            .ToArray();
        if (rows.Count == 0)
            return rings;

        if (levels.Count == 1)
        {
            foreach (var row in rows)
                rings[0].Add(new SunburstRingNode(
                    GetLabel(levels, 0, row, fallbackCategories),
                    values[row]!.Value,
                    row,
                    row,
                    IsAggregate: false));

            return rings;
        }

        AddParents(depth: 0, rows, inheritedPaletteIndex: -1);
        return rings;

        void AddParents(int depth, IReadOnlyList<int> childRows, int inheritedPaletteIndex)
        {
            var groupStart = 0;
            while (groupStart < childRows.Count)
            {
                var label = GetLabel(levels, depth, childRows[groupStart], fallbackCategories);
                var groupEnd = groupStart + 1;
                if (depth < levels.Count - 1)
                {
                    while (groupEnd < childRows.Count && string.Equals(
                        GetLabel(levels, depth, childRows[groupEnd], fallbackCategories),
                        label,
                        StringComparison.Ordinal))
                    {
                        groupEnd++;
                    }
                }

                var groupRows = childRows.Skip(groupStart).Take(groupEnd - groupStart).ToArray();
                var paletteIndex = inheritedPaletteIndex >= 0 ? inheritedPaletteIndex : rings[depth].Count;
                var groupValue = groupRows.Sum(row => values[row]!.Value);
                var isLeaf = depth == levels.Count - 1;
                rings[depth].Add(new SunburstRingNode(
                    label,
                    groupValue,
                    isLeaf && groupRows.Length == 1 ? groupRows[0] : -1,
                    paletteIndex,
                    IsAggregate: !isLeaf || groupRows.Length != 1));

                if (!isLeaf)
                    AddParents(depth + 1, groupRows, paletteIndex);

                groupStart = groupEnd;
            }
        }
    }

    private static string GetLabel(
        IReadOnlyList<IReadOnlyList<string>> levels,
        int level,
        int pointIndex,
        IReadOnlyList<string> fallbackCategories)
    {
        if (level < levels.Count && pointIndex < levels[level].Count)
            return levels[level][pointIndex] ?? string.Empty;
        if (level == levels.Count - 1 && pointIndex < fallbackCategories.Count)
            return fallbackCategories[pointIndex] ?? string.Empty;
        return $"Item {pointIndex + 1}";
    }
}
