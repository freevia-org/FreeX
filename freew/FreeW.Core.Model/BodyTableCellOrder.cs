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
        ArgumentNullException.ThrowIfNull(cell);
        if (cell.NestedTableParagraphOffsets.Count > cell.NestedTables.Count)
            throw new InvalidOperationException("A body cell has more nested-table hints than children.");
        var positions = Math.Max(1, cell.Paragraphs.Count);
        foreach (var offset in cell.NestedTableParagraphOffsets)
            if (offset < 0 || offset >= positions)
                throw new InvalidOperationException("A body nested-table hint must precede the final paragraph.");
        var result = new List<Block>(cell.Paragraphs.Count + cell.NestedTables.Count);
        for (var paragraph = 0; paragraph < positions; paragraph++)
        {
            for (var child = 0; child < cell.NestedTables.Count; child++)
                if ((child < cell.NestedTableParagraphOffsets.Count ? cell.NestedTableParagraphOffsets[child] : 0) == paragraph)
                    result.Add(cell.NestedTables[child]);
            if (paragraph < cell.Paragraphs.Count) result.Add(cell.Paragraphs[paragraph]);
        }
        return result.AsReadOnly();
    }
}
