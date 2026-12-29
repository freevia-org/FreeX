namespace FreeW.Core.Model;

/// <summary>Rendered block shape supplied by a host; null item count means a non-list block.</summary>
public readonly record struct MirrorRenderedBlock(int? ListItemCount, bool IsParagraph);

public static class MirrorColumnSafetyPlanner
{
    public static bool PaintSpansOverlap(HorizontalSpan left, HorizontalSpan right) =>
        Math.Max(left.LeftPt, right.LeftPt) < Math.Min(left.RightPt, right.RightPt);

    /// <summary>Whether mirrored outdents can cross a column gap or the physical sheet edge.
    /// Dimensions are points. Equality is safe: touching edges do not overlap.</summary>
    public static bool HasOverlap(int columnCount, double leftMarginPt, double rightMarginPt,
        double columnGapPt, double expansionPt) =>
        columnCount > 1 && (expansionPt > Math.Min(leftMarginPt, rightMarginPt)
            || 2 * expansionPt > columnGapPt);

    /// <summary>Require a monotone, complete source-to-rendered mapping before projecting lists.
    /// A rendered list may own several source paragraphs, one per item; other blocks may not.</summary>
    public static bool IsSafeListMapping(IReadOnlyList<MirrorRenderedBlock> rendered,
        IReadOnlyList<int> starts, IReadOnlyList<Block> source)
    {
        if (starts.Count != source.Count || starts.Any(start => start < 0 || start >= rendered.Count))
            return false;
        for (var i = 1; i < starts.Count; i++)
            if (starts[i] < starts[i - 1])
                return false;
        var owners = starts.Select((start, index) => (start, index))
            .GroupBy(entry => entry.start).ToDictionary(group => group.Key, group => group.Select(entry => entry.index).ToArray());
        for (var i = 0; i < rendered.Count; i++)
        {
            owners.TryGetValue(i, out var mapped);
            if (rendered[i].ListItemCount is { } count)
            {
                if (mapped is null || mapped.Length != count
                    || mapped.Any(index => source[index] is not Paragraph { Formatting.ListKind: not ListKind.None }))
                    return false;
            }
            else if (mapped is { Length: > 1 })
                return false;
            else if (mapped is { Length: 1 }
                && source[mapped[0]] is Paragraph { Formatting.ListKind: not ListKind.None } paragraph
                && !(paragraph.Formatting.ListKind == ListKind.MultiLevel
                    && string.Equals(paragraph.StyleId, "Heading1", StringComparison.OrdinalIgnoreCase)
                    && rendered[i].IsParagraph))
                return false;
        }
        return true;
    }
}
