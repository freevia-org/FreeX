using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Moves the covered part of each data-validation or conditional-format range with a same-sheet
/// cell move, leaving any uncovered remainder at its original address.
/// </summary>
public static class MoveRuleRangeSupport
{
    public static List<GridRange> MoveCoveredParts(
        IEnumerable<GridRange> ranges,
        GridRange movedCells,
        long rowDelta,
        long columnDelta)
    {
        var candidates = new List<GridRange>();
        GridRange? preferredAnchorRange = null;
        var isFirstRange = true;
        foreach (var range in ranges)
        {
            if (!range.Overlaps(movedCells))
            {
                candidates.Add(range);
                if (isFirstRange)
                    preferredAnchorRange = range;
                isFirstRange = false;
                continue;
            }

            var remainder = GridRangeSubtraction.Subtract(range, movedCells).ToList();
            var movedPart = Translate(Intersect(range, movedCells), rowDelta, columnDelta);
            candidates.AddRange(remainder);
            candidates.Add(movedPart);

            if (isFirstRange)
            {
                var anchorRemainderIndex = remainder.FindIndex(candidate => candidate.Contains(range.Start));
                preferredAnchorRange = anchorRemainderIndex >= 0 ? remainder[anchorRemainderIndex] : movedPart;
            }
            isFirstRange = false;
        }

        var result = new List<GridRange>();
        if (preferredAnchorRange is { } anchorRange)
            result.Add(anchorRange);

        var skippedPreferredRange = false;
        foreach (var candidate in candidates)
        {
            if (!skippedPreferredRange && preferredAnchorRange is { } preferredRange && preferredRange.Equals(candidate))
            {
                skippedPreferredRange = true;
                continue;
            }

            var uncovered = new List<GridRange> { candidate };
            foreach (var existing in result)
            {
                uncovered = uncovered.SelectMany(range => GridRangeSubtraction.Subtract(range, existing)).ToList();
                if (uncovered.Count == 0)
                    break;
            }

            result.AddRange(uncovered);
        }

        return result;
    }

    private static GridRange Intersect(GridRange left, GridRange right)
    {
        var top = Math.Max(left.Start.Row, right.Start.Row);
        var bottom = Math.Min(left.End.Row, right.End.Row);
        var firstColumn = Math.Max(left.Start.Col, right.Start.Col);
        var lastColumn = Math.Min(left.End.Col, right.End.Col);
        return new GridRange(
            new CellAddress(left.Start.Sheet, top, firstColumn),
            new CellAddress(left.Start.Sheet, bottom, lastColumn));
    }

    private static GridRange Translate(GridRange range, long rowDelta, long columnDelta) =>
        new(
            new CellAddress(range.Start.Sheet, (uint)(range.Start.Row + rowDelta), (uint)(range.Start.Col + columnDelta)),
            new CellAddress(range.End.Sheet, (uint)(range.End.Row + rowDelta), (uint)(range.End.Col + columnDelta)));
}
