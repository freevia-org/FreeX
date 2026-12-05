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

    /// <summary>
    /// Maps the authored child boundaries through a paragraph splice without rewriting absent hints.
    /// A child strictly inside the removed range makes the splice destructive and is refused.
    /// Replacement paragraphs occupy that range; a pure insertion extends its preceding content.
    /// </summary>
    public static bool TryMapParagraphSpliceHints(TableCell cell, int first, int removeCount,
        int insertCount, out int[] offsets)
    {
        ArgumentNullException.ThrowIfNull(cell);
        offsets = [];
        if (first < 0 || first > cell.Paragraphs.Count || removeCount < 0
            || removeCount > cell.Paragraphs.Count - first || insertCount < 0) return false;
        try { ValidateHints(cell); } catch (InvalidOperationException) { return false; }
        var nextCount = cell.Paragraphs.Count - removeCount + insertCount;
        // Legacy empty cells may be read, or given their first authored paragraph, without
        // materializing a placeholder. An edit cannot remove an authored final cell paragraph.
        if (nextCount == 0 && cell.Paragraphs.Count > 0) return false;
        for (var child = 0; child < cell.NestedTables.Count; child++)
        {
            var hint = child < cell.NestedTableParagraphOffsets.Count ? cell.NestedTableParagraphOffsets[child] : 0;
            if (removeCount > 0 && hint > first && hint < first + removeCount) return false;
        }
        offsets = new int[cell.NestedTableParagraphOffsets.Count];
        for (var index = 0; index < offsets.Length; index++)
        {
            var hint = cell.NestedTableParagraphOffsets[index];
            var mapped = hint;
            if (removeCount == 0)
            {
                if (hint >= first && cell.Paragraphs.Count > 0) mapped += insertCount;
            }
            else if (hint >= first + removeCount) mapped += insertCount - removeCount;
            if (mapped < 0 || mapped >= Math.Max(1, nextCount)) { offsets = []; return false; }
            offsets[index] = mapped;
        }
        return true;
    }

    /// <summary>Applies a local body splice and its exact raw hints after a complete pure preflight.</summary>
    public static bool TrySpliceParagraphs(TableCell cell, int first, int removeCount,
        IReadOnlyList<Paragraph> replacement)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        if (!TryMapParagraphSpliceHints(cell, first, removeCount, replacement.Count, out var offsets)) return false;
        var inserted = replacement.ToArray();
        if (inserted.Any(paragraph => paragraph is null)) return false;
        cell.Paragraphs.RemoveRange(first, removeCount);
        cell.Paragraphs.InsertRange(first, inserted);
        cell.NestedTableParagraphOffsets.Clear(); cell.NestedTableParagraphOffsets.AddRange(offsets);
        return true;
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
