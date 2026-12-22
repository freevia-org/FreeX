namespace FreeW.App.Presentation.DocumentView;

public sealed record TableRowFragmentCell(
    IReadOnlyList<double> ItemHeights, double TopPadding, double BottomPadding,
    IReadOnlyList<TableRowParagraphFlow>? Paragraphs = null);

public sealed record TableRowParagraphFlow(int Start, int Count, bool WidowControl, bool KeepLinesTogether);

public readonly record struct TableRowItemPlacement(int FragmentIndex, double OffsetY);

public sealed record TableRowFragmentPlan(
    IReadOnlyList<double> FragmentHeights,
    IReadOnlyList<IReadOnlyList<TableRowItemPlacement>> CellItems);

/// <summary>Places indivisible line boxes independently in each cell of a split row.</summary>
public static class TableRowFragmentPlanner
{
    /// <summary>Maps content into already scheduled, possibly nonadjacent merged-cell regions.</summary>
    public static IReadOnlyList<TableRowItemPlacement>? PlaceWithinSegments(
        IReadOnlyList<double> itemHeights, IReadOnlyList<double> segmentHeights, double leadingOffset,
        IReadOnlyList<TableRowParagraphFlow>? paragraphs = null)
    {
        ArgumentNullException.ThrowIfNull(itemHeights);
        ArgumentNullException.ThrowIfNull(segmentHeights);
        if (!double.IsFinite(leadingOffset) || leadingOffset < 0
            || segmentHeights.Any(h => !double.IsFinite(h) || h <= 0)
            || itemHeights.Any(h => !double.IsFinite(h) || h <= 0)
            || (paragraphs?.Any(p => p.Start < 0 || p.Count <= 0
                || p.Start > itemHeights.Count - p.Count) ?? false))
            return null;

        var result = new List<TableRowItemPlacement>(itemHeights.Count);
        var segment = 0;
        var offset = leadingOffset;
        while (result.Count < itemHeights.Count)
        {
            var height = itemHeights[result.Count];
            while (segment < segmentHeights.Count && offset + height > segmentHeights[segment] + 0.0001)
            {
                offset = Math.Max(0, offset - segmentHeights[segment]);
                segment++;
            }
            if (segment == segmentHeights.Count)
                return null;
            var paragraph = paragraphs?.FirstOrDefault(p =>
                result.Count >= p.Start && result.Count < p.Start + p.Count);
            if (paragraph is not null)
            {
                var remaining = paragraph.Start + paragraph.Count - result.Count;
                var fits = 0;
                var probe = offset;
                while (fits < remaining && probe + itemHeights[result.Count + fits] <= segmentHeights[segment] + 0.0001)
                    probe += itemHeights[result.Count + fits++];
                var take = DocumentParagraphPaginationPlanner.PlanLinesOnCurrentPage(
                    remaining, fits, paragraph.WidowControl, paragraph.KeepLinesTogether);
                if (take == 0 && segment > 0 && offset < 0.0001)
                    take = fits;
                if (take == 0)
                {
                    segment++;
                    offset = 0;
                    continue;
                }
                for (var line = 0; line < take; line++)
                {
                    result.Add(new(segment, offset));
                    offset += itemHeights[result.Count - 1];
                }
                continue;
            }
            result.Add(new(segment, offset));
            offset += height;
        }
        return result;
    }

    public static TableRowFragmentPlan? Plan(
        IReadOnlyList<TableRowFragmentCell> cells, Func<int, double> fragmentCapacity, bool firstFragmentAtPageTop = false)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(fragmentCapacity);
        if (cells.Count == 0 || cells.Any(c => c.TopPadding < 0 || c.BottomPadding < 0
            || !double.IsFinite(c.TopPadding + c.BottomPadding)
            || c.ItemHeights.Any(h => !double.IsFinite(h) || h <= 0)
            || (c.Paragraphs?.Any(p => p.Start < 0 || p.Count <= 0
                || p.Start > c.ItemHeights.Count - p.Count) ?? false)))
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
                    var paragraph = cell.Paragraphs?.FirstOrDefault(p =>
                        placements[c].Count >= p.Start && placements[c].Count < p.Start + p.Count);
                    if (paragraph is not null)
                    {
                        var remaining = paragraph.Start + paragraph.Count - placements[c].Count;
                        var fits = 0;
                        var probe = used;
                        while (fits < remaining && probe + cell.ItemHeights[placements[c].Count + fits]
                            + cell.BottomPadding <= capacity + 0.0001)
                        {
                            probe += cell.ItemHeights[placements[c].Count + fits];
                            fits++;
                        }
                        if (fits == 0)
                            break;
                        var atTop = Math.Abs(used - cell.TopPadding) < 0.0001
                            && (heights.Count > 0 || firstFragmentAtPageTop);
                        var take = DocumentParagraphPaginationPlanner.PlanLinesOnCurrentPage(
                            remaining, fits, paragraph.WidowControl, paragraph.KeepLinesTogether);
                        if (take == 0 && atTop)
                            take = fits;
                        if (take == 0)
                            break;
                        for (var line = 0; line < take; line++)
                        {
                            placements[c].Add(new(heights.Count, used));
                            used += cell.ItemHeights[placements[c].Count - 1];
                        }
                        if (take < remaining)
                            break;
                        continue;
                    }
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
            if (!progress && !(heights.Count == 0 && !firstFragmentAtPageTop && cells.Any(c => c.Paragraphs is { Count: > 0 })))
                return null;
            heights.Add(height);
        }
        return new(heights, placements);
    }
}
