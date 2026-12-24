using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public static class PastePlacementPolicy
{
    /// <summary>Use the selection for complete repeats, otherwise paste once at its start.</summary>
    public static GridRange NormalizePasteSelection(GridRange sourceRange, GridRange selection, bool transpose)
    {
        var rows = transpose ? sourceRange.ColCount : sourceRange.RowCount;
        var cols = transpose ? sourceRange.RowCount : sourceRange.ColCount;
        return selection.RowCount % rows == 0 && selection.ColCount % cols == 0
            ? selection
            : new GridRange(selection.Start, selection.Start);
    }

    public static GridRange ExpandDestinationRange(GridRange sourceRange, GridRange destination, bool transpose)
    {
        var minimum = GetDestinationRange(sourceRange, destination.Start, transpose);
        return new GridRange(destination.Start, new CellAddress(destination.Start.Sheet,
            Math.Max(destination.End.Row, minimum.End.Row), Math.Max(destination.End.Col, minimum.End.Col)));
    }

    public static IEnumerable<(CellAddress Anchor, GridRange SourceClip)> EnumerateClippedTiles(
        GridRange sourceRange, GridRange footprint, bool transpose)
    {
        var rows = transpose ? sourceRange.ColCount : sourceRange.RowCount;
        var cols = transpose ? sourceRange.RowCount : sourceRange.ColCount;
        for (var row = footprint.Start.Row; row <= footprint.End.Row; row += rows)
        for (var col = footprint.Start.Col; col <= footprint.End.Col; col += cols)
        {
            var tileRows = Math.Min(rows, footprint.End.Row - row + 1);
            var tileCols = Math.Min(cols, footprint.End.Col - col + 1);
            var sourceRows = transpose ? tileCols : tileRows;
            var sourceCols = transpose ? tileRows : tileCols;
            yield return (new CellAddress(footprint.Start.Sheet, row, col), new GridRange(sourceRange.Start,
                new CellAddress(sourceRange.Start.Sheet, sourceRange.Start.Row + sourceRows - 1,
                    sourceRange.Start.Col + sourceCols - 1)));
        }
    }

    public static IEnumerable<GridRange> MapIncludedRanges(GridRange sourceRange, GridRange footprint,
        bool transpose, IReadOnlyList<GridRange> includedRanges)
    {
        foreach (var (anchor, clip) in EnumerateClippedTiles(sourceRange, footprint, transpose))
        foreach (var included in includedRanges)
            if (GridRange.TryIntersect(included, clip, out var intersection))
                yield return MapRange(intersection, sourceRange, anchor, transpose);
    }

    public static IEnumerable<GridRange> IntersectIncludedRanges(GridRange range, IReadOnlyList<GridRange>? includedRanges)
    {
        if (includedRanges is null)
        {
            yield return range;
            yield break;
        }

        foreach (var included in includedRanges)
            if (GridRange.TryIntersect(range, included, out var intersection))
                yield return intersection;
    }

    public static IEnumerable<CellAddress> EnumerateTileAnchors(
        GridRange sourceRange,
        CellAddress destination,
        GridRange? destinationRange,
        bool transpose)
    {
        if (destinationRange is not { } targetRange)
        {
            yield return destination;
            yield break;
        }

        var pasteRows = transpose ? sourceRange.ColCount : sourceRange.RowCount;
        var pasteCols = transpose ? sourceRange.RowCount : sourceRange.ColCount;
        var targetRows = targetRange.RowCount;
        var targetCols = targetRange.ColCount;

        if (targetRows <= pasteRows && targetCols <= pasteCols)
        {
            yield return targetRange.Start;
            yield break;
        }

        for (var rowOffset = 0U; rowOffset + pasteRows <= targetRows; rowOffset += pasteRows)
        {
            for (var colOffset = 0U; colOffset + pasteCols <= targetCols; colOffset += pasteCols)
            {
                yield return new CellAddress(
                    targetRange.Start.Sheet,
                    targetRange.Start.Row + rowOffset,
                    targetRange.Start.Col + colOffset);
            }
        }
    }

    public static IEnumerable<(T Source, CellAddress Destination)> EnumerateMappedItems<T>(
        IEnumerable<T> sources,
        Func<T, CellAddress> sourceAddress,
        GridRange sourceRange,
        CellAddress destination,
        GridRange? destinationRange,
        bool transpose)
    {
        foreach (var tileAnchor in EnumerateTileAnchors(sourceRange, destination, destinationRange, transpose))
        {
            foreach (var source in sources)
                yield return (source, MapAddress(sourceAddress(source), sourceRange, tileAnchor, transpose));
        }
    }

    public static CellAddress MapAddress(
        CellAddress source,
        GridRange sourceRange,
        CellAddress destination,
        bool transpose)
    {
        var rowOffset = source.Row - sourceRange.Start.Row;
        var colOffset = source.Col - sourceRange.Start.Col;
        return transpose
            ? new CellAddress(destination.Sheet, destination.Row + colOffset, destination.Col + rowOffset)
            : new CellAddress(destination.Sheet, destination.Row + rowOffset, destination.Col + colOffset);
    }

    public static GridRange MapRange(
        GridRange range,
        GridRange sourceRange,
        CellAddress destination,
        bool transpose) =>
        new(
            MapAddress(range.Start, sourceRange, destination, transpose),
            MapAddress(range.End, sourceRange, destination, transpose));

    public static GridRange GetDestinationRange(
        GridRange sourceRange,
        CellAddress destination,
        bool transpose)
    {
        var rowCount = transpose ? sourceRange.ColCount : sourceRange.RowCount;
        var colCount = transpose ? sourceRange.RowCount : sourceRange.ColCount;
        return new GridRange(
            destination,
            new CellAddress(destination.Sheet, destination.Row + rowCount - 1, destination.Col + colCount - 1));
    }
}
