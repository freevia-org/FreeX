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

        // Resolve sparse category columns once. Looking backward during recursive grouping would
        // rescan blank runs for every row, making large Sunburst sources quadratic in row count.
        var resolvedLabels = new string[levels.Count][];
        for (var depth = 0; depth < levels.Count; depth++)
        {
            var labels = new string[values.Count];
            string? previousLabel = null;
            for (var index = 0; index < labels.Length; index++)
            {
                var label = index < levels[depth].Count ? levels[depth][index] : string.Empty;
                if (string.IsNullOrEmpty(label))
                    label = previousLabel ?? string.Empty;
                if (string.IsNullOrEmpty(label) && depth == levels.Count - 1 && index < fallbackCategories.Count)
                    label = fallbackCategories[index];
                if (!string.IsNullOrEmpty(label))
                    previousLabel = label;
                else
                    label = $"Item {index + 1}";

                labels[index] = label;
            }
            resolvedLabels[depth] = labels;
        }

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
                    resolvedLabels[0][row],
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
                var label = resolvedLabels[depth][row];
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

}
