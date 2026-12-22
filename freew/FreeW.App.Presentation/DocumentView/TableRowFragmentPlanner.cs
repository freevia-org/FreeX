namespace FreeW.App.Presentation.DocumentView;

public sealed record TableRowFragmentCell(
    IReadOnlyList<double> ItemHeights, double TopPadding, double BottomPadding);

public readonly record struct TableRowItemPlacement(int FragmentIndex, double OffsetY);

public sealed record TableRowFragmentPlan(
    IReadOnlyList<double> FragmentHeights,
    IReadOnlyList<IReadOnlyList<TableRowItemPlacement>> CellItems);

/// <summary>Places indivisible line boxes independently in each cell of a split row.</summary>
public static class TableRowFragmentPlanner
{
    /// <summary>Maps content into already scheduled, possibly nonadjacent merged-cell regions.</summary>
    public static IReadOnlyList<TableRowItemPlacement>? PlaceWithinSegments(
        IReadOnlyList<double> itemHeights, IReadOnlyList<double> segmentHeights, double leadingOffset)
    {
        ArgumentNullException.ThrowIfNull(itemHeights);
        ArgumentNullException.ThrowIfNull(segmentHeights);
        if (!double.IsFinite(leadingOffset) || leadingOffset < 0
            || segmentHeights.Any(h => !double.IsFinite(h) || h <= 0)
            || itemHeights.Any(h => !double.IsFinite(h) || h <= 0))
            return null;

        var result = new List<TableRowItemPlacement>(itemHeights.Count);
        var segment = 0;
        var offset = leadingOffset;
        foreach (var height in itemHeights)
        {
            while (segment < segmentHeights.Count && offset + height > segmentHeights[segment] + 0.0001)
            {
                offset = Math.Max(0, offset - segmentHeights[segment]);
                segment++;
            }
            if (segment == segmentHeights.Count)
                return null;
            result.Add(new(segment, offset));
            offset += height;
        }
        return result;
    }

    public static TableRowFragmentPlan? Plan(
        IReadOnlyList<TableRowFragmentCell> cells, Func<int, double> fragmentCapacity)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(fragmentCapacity);
        if (cells.Count == 0 || cells.Any(c => c.TopPadding < 0 || c.BottomPadding < 0
            || !double.IsFinite(c.TopPadding + c.BottomPadding)
            || c.ItemHeights.Any(h => !double.IsFinite(h) || h <= 0)))
            return null;

        var placements = cells.Select(_ => new List<TableRowItemPlacement>()).ToArray();
        var heights = new List<double>();
        while (cells.Where((cell, index) => placements[index].Count < cell.ItemHeights.Count).Any())
        {
            var capacity = fragmentCapacity(heights.Count);
            if (!double.IsFinite(capacity) || capacity <= 0 || heights.Count >= 10000)
                return null;
            var height = 0d;
            var progress = false;
            for (var c = 0; c < cells.Count; c++)
            {
                var cell = cells[c];
                var used = cell.TopPadding;
                var start = placements[c].Count;
                while (placements[c].Count < cell.ItemHeights.Count)
                {
                    var itemHeight = cell.ItemHeights[placements[c].Count];
                    if (used + itemHeight + cell.BottomPadding > capacity + 0.0001)
                        break;
                    placements[c].Add(new(heights.Count, used));
                    used += itemHeight;
                }
                if (placements[c].Count > start)
                {
                    progress = true;
                    height = Math.Max(height, used + cell.BottomPadding);
                }
            }
            if (!progress)
                return null;
            heights.Add(height);
        }
        return new(heights, placements);
    }
}
