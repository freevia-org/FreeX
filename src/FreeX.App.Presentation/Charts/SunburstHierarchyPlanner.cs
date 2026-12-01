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
            // A Sunburst is a hierarchy of category values, not a hierarchy of adjacent runs.
            // Merge repeated labels under the same parent even when their source rows are
            // separated, while retaining the first-seen order used by Excel's category tree.
            var groups = new List<(string Label, List<int> Rows)>();
            var groupByLabel = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in childRows)
            {
                var label = GetLabel(levels, depth, row, fallbackCategories);
                if (!groupByLabel.TryGetValue(label, out var groupIndex))
                {
                    groupIndex = groups.Count;
                    groupByLabel.Add(label, groupIndex);
                    groups.Add((label, []));
                }
                groups[groupIndex].Rows.Add(row);
            }

            foreach (var (label, groupRows) in groups)
            {
                var paletteIndex = inheritedPaletteIndex >= 0 ? inheritedPaletteIndex : rings[depth].Count;
                var groupValue = 0d;
                foreach (var row in groupRows)
                    groupValue += values[row]!.Value;
                var isLeaf = depth == levels.Count - 1;
                rings[depth].Add(new SunburstRingNode(
                    label,
                    groupValue,
                    isLeaf && groupRows.Count == 1 ? groupRows[0] : -1,
                    paletteIndex,
                    IsAggregate: !isLeaf || groupRows.Count != 1));

                if (!isLeaf)
                    AddParents(depth + 1, groupRows, paletteIndex);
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
        {
            var label = levels[level][pointIndex];
            if (!string.IsNullOrEmpty(label))
                return label;

            // Excel accepts sparse hierarchical source tables: an empty category cell inherits
            // the preceding category at that level instead of creating an empty chart node.
            for (var previousIndex = pointIndex - 1; previousIndex >= 0; previousIndex--)
            {
                var previousLabel = levels[level][previousIndex];
                if (!string.IsNullOrEmpty(previousLabel))
                    return previousLabel;
            }
        }
        if (level == levels.Count - 1 && pointIndex < fallbackCategories.Count)
        {
            var fallback = fallbackCategories[pointIndex];
            if (!string.IsNullOrEmpty(fallback))
                return fallback;
        }
        return $"Item {pointIndex + 1}";
    }
}
