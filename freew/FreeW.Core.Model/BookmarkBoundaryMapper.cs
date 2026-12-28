namespace FreeW.Core.Model;

/// <summary>Maps run-relative bookmark boundaries through operations that rebuild paragraph runs.</summary>
internal static class BookmarkBoundaryMapper
{
    internal sealed record Position(BookmarkBoundary? Boundary, int TextOffset, int ZeroWidthOrdinal,
        PermissionBoundary? Permission = null);

    public static IReadOnlyList<Position> Capture(Paragraph paragraph)
    {
        if (paragraph.BookmarkBoundaries.Count == 0 && paragraph.PermissionBoundaries.Count == 0)
            return [];

        var offsets = new int[paragraph.Runs.Count + 1];
        for (var index = 0; index < paragraph.Runs.Count; index++)
            offsets[index + 1] = offsets[index] + paragraph.Runs[index].Text.Length;

        Position At(int index, BookmarkBoundary? bookmark, PermissionBoundary? permission)
        {
            var runIndex = Math.Clamp(index, 0, paragraph.Runs.Count);
            var zeroWidthOrdinal = 0;
            for (var i = runIndex - 1; i >= 0 && paragraph.Runs[i].Text.Length == 0; i--)
                zeroWidthOrdinal++;
            return new Position(bookmark, offsets[runIndex], zeroWidthOrdinal, permission);
        }

        return paragraph.BookmarkBoundaries.Select(boundary => At(boundary.RunIndex, boundary, null))
            .Concat(paragraph.PermissionBoundaries.Select(boundary => At(boundary.RunIndex, null, boundary)))
            .OrderBy(position => position.TextOffset).ToArray();
    }

    public static void Restore(
        Paragraph paragraph,
        IReadOnlyList<Position> positions,
        Func<int, int>? mapOffset = null,
        Func<Run, bool>? advancesOffset = null)
    {
        if (positions.Count == 0)
            return;

        advancesOffset ??= static _ => true;
        paragraph.BookmarkBoundaries.Clear();
        paragraph.PermissionBoundaries.Clear();
        foreach (var position in positions)
        {
            var offset = Math.Max(0, mapOffset?.Invoke(position.TextOffset) ?? position.TextOffset);
            var runIndex = EnsureRunBoundary(paragraph, offset, advancesOffset);
            var remainingZeroWidthRuns = position.ZeroWidthOrdinal;
            while (remainingZeroWidthRuns > 0
                && runIndex < paragraph.Runs.Count
                && paragraph.Runs[runIndex].Text.Length == 0)
            {
                runIndex++;
                remainingZeroWidthRuns--;
            }
            if (position.Boundary is { } bookmark)
                paragraph.BookmarkBoundaries.Add(bookmark with { RunIndex = runIndex });
            if (position.Permission is { } permission)
                paragraph.PermissionBoundaries.Add(permission with { RunIndex = runIndex });
        }
    }

    public static void CopyMapped(
        Paragraph source,
        Paragraph target,
        Func<Run, bool>? targetAdvancesOffset = null)
    {
        Restore(target, Capture(source), advancesOffset: targetAdvancesOffset);
    }

    public static void RestoreAfterRemovingRanges(Paragraph paragraph, IReadOnlyList<Position> positions,
        IReadOnlyList<(int Start, int Length)> removed)
    {
        Restore(paragraph, positions, offset => offset - removed.Sum(range =>
            Math.Clamp(offset - range.Start, 0, range.Length)));
    }

    internal static int EnsureRunBoundaryAtTextOffset(Paragraph paragraph, int textOffset) =>
        EnsureRunBoundary(paragraph, textOffset, static _ => true);

    private static int EnsureRunBoundary(Paragraph paragraph, int targetOffset, Func<Run, bool> advancesOffset)
    {
        var offset = 0;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            if (!advancesOffset(run))
                continue;

            if (targetOffset <= offset)
                return index;

            var nextOffset = offset + run.Text.Length;
            if (targetOffset < nextOffset)
            {
                var localOffset = targetOffset - offset;
                var head = RevisionEditPlanner.CloneRunWithText(run, run.Text[..localOffset]);
                var tail = RevisionEditPlanner.CloneRunWithText(run, run.Text[localOffset..]);
                paragraph.Runs[index] = head;
                paragraph.Runs.Insert(index + 1, tail);
                return index + 1;
            }

            offset = nextOffset;
            if (targetOffset == offset)
                return index + 1;
        }

        return paragraph.Runs.Count;
    }
}
