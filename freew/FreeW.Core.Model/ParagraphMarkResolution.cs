namespace FreeW.Core.Model;

/// <summary>Source-preserving metadata and cell-order rules shared by bulk and single mark resolution.</summary>
internal static class ParagraphMarkResolution
{
    internal static bool CanMerge(Paragraph earlier, Paragraph later) => !ReferenceEquals(earlier, later)
        && ReferenceEquals(earlier.BlockContentControl, later.BlockContentControl)
        && ReferenceEquals(earlier.BlockCustomXml, later.BlockCustomXml)
        && ValidOwner(earlier) && ValidOwner(later);

    private static bool ValidOwner(Paragraph paragraph)
    {
        if (paragraph.BookmarkBoundaries.Any(boundary => boundary.RunIndex < 0 || boundary.RunIndex > paragraph.Runs.Count
            || boundary.Kind is not (BookmarkBoundaryKind.Start or BookmarkBoundaryKind.End))) return false;
        var seen = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
        for (var wrapper = paragraph.BlockContentControl; wrapper is not null; wrapper = wrapper.Parent)
            if (!seen.Add(wrapper) || wrapper.LockMode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked)
                return false;
        return true;
    }

    internal static bool CanSplice(IList<Paragraph> paragraphs, int index, int removeCount, int insertCount,
        TableCell? ownerCell, out int[] offsets)
    {
        offsets = [];
        return ownerCell is null || ReferenceEquals(ownerCell.Paragraphs, paragraphs)
            && BodyTableCellOrder.TryMapParagraphSpliceHints(ownerCell, index, removeCount, insertCount, out offsets);
    }

    internal static bool CanMerge(IList<Paragraph> paragraphs, int index, TableCell? ownerCell) =>
        index >= 0 && index + 1 < paragraphs.Count && CanMerge(paragraphs[index], paragraphs[index + 1])
        && CanSplice(paragraphs, index, 2, 1, ownerCell, out _);

    internal static void MergeContent(Paragraph earlier, Paragraph later)
    {
        var shift = earlier.Runs.Count;
        var laterMarkers = later.BookmarkBoundaries.ToArray();
        var names = earlier.BookmarkNames.Concat(later.BookmarkNames).Distinct(StringComparer.Ordinal).ToArray();
        later.Runs.InsertRange(0, earlier.Runs);
        later.BookmarkNames.Clear(); later.BookmarkNames.AddRange(names);
        later.BookmarkBoundaries.Clear(); later.BookmarkBoundaries.AddRange(earlier.BookmarkBoundaries);
        later.BookmarkBoundaries.AddRange(laterMarkers.Select(marker => marker with { RunIndex = shift + marker.RunIndex }));
    }

    internal static void PublishOffsets(TableCell? ownerCell, int[] offsets)
    {
        if (ownerCell is null) return;
        ownerCell.NestedTableParagraphOffsets.Clear(); ownerCell.NestedTableParagraphOffsets.AddRange(offsets);
    }

    internal static bool IsEmptyUnanchored(Paragraph paragraph) => paragraph.Runs.Count == 0
        && paragraph.BookmarkNames.Count == 0 && paragraph.BookmarkBoundaries.Count == 0;

    internal static void RemoveRun(Paragraph paragraph, int index)
    {
        paragraph.Runs.RemoveAt(index);
        for (var marker = 0; marker < paragraph.BookmarkBoundaries.Count; marker++)
        {
            var boundary = paragraph.BookmarkBoundaries[marker];
            if (boundary.RunIndex > index) paragraph.BookmarkBoundaries[marker] = boundary with { RunIndex = boundary.RunIndex - 1 };
        }
    }
}
