namespace FreeW.Core.Model;

/// <summary>Reading order for an ordinary body table cell, retaining its original source nodes.</summary>
public static class BodyTableCellOrder
{
    /// <summary>
    /// Each child hint independently counts preceding paragraphs; an absent hint is zero and ties
    /// retain the stored child index. This does not capture ancestry or validate strict ordered stories.
    /// An empty legacy cell contributes no paragraph; a writer may project its required final paragraph.
    /// </summary>
    public static IReadOnlyList<Block> Blocks(TableCell cell)
    {
        ValidateHints(cell);
        var childrenByOffset = new Dictionary<int, List<Table>>();
        for (var child = 0; child < cell.NestedTables.Count; child++)
        {
            var offset = child < cell.NestedTableParagraphOffsets.Count ? cell.NestedTableParagraphOffsets[child] : 0;
            if (!childrenByOffset.TryGetValue(offset, out var children))
                childrenByOffset.Add(offset, children = []);
            children.Add(cell.NestedTables[child]);
        }
        var result = new List<Block>(cell.Paragraphs.Count + cell.NestedTables.Count);
        for (var paragraph = 0; paragraph < Math.Max(1, cell.Paragraphs.Count); paragraph++)
        {
            if (childrenByOffset.TryGetValue(paragraph, out var children)) result.AddRange(children);
            if (paragraph < cell.Paragraphs.Count) result.Add(cell.Paragraphs[paragraph]);
        }
        return result.AsReadOnly();
    }

    /// <summary>Validates local hint counts/ranges without materializing blocks or capturing ancestry.</summary>
    public static void ValidateHints(TableCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        if (cell.NestedTableParagraphOffsets.Count > cell.NestedTables.Count)
            throw new InvalidOperationException("A body cell has more nested-table hints than children.");
        var positions = Math.Max(1, cell.Paragraphs.Count);
        foreach (var offset in cell.NestedTableParagraphOffsets)
            if (offset < 0 || offset >= positions)
                throw new InvalidOperationException("A body nested-table hint must precede the final paragraph.");
    }
}
