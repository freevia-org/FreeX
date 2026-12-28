using FreeX.Core.Model;

namespace FreeX.App.Services;

public sealed partial class WorkbookSession
{
    /// <summary>
    /// The selected areas an edit acts on. While a filter is applied, Excel (COM-verified) clears,
    /// formats, fills, types into and deletes only the visible rows of a selection, so each area is
    /// split into its bands of visible rows. Without a filter the areas are returned unchanged.
    /// </summary>
    private IReadOnlyList<GridRange> GetEditSelectionRanges() =>
        VisibleRowBandsInFilterMode(GetSelectionSizingRanges());

    private IReadOnlyList<GridRange> VisibleRowBandsInFilterMode(IReadOnlyList<GridRange> ranges)
    {
        List<GridRange>? split = null;
        for (var i = 0; i < ranges.Count; i++)
        {
            var bands = VisibleRowBands(ranges[i]);
            if (bands is null)
            {
                split?.Add(ranges[i]);
                continue;
            }

            split ??= ranges.Take(i).ToList();
            split.AddRange(bands);
        }

        // A selection that is all hidden rows keeps its areas, so the edit still reports on them.
        return split is { Count: > 0 } ? split : ranges;
    }

    /// <summary>The visible row bands of <paramref name="range"/>, or null when no row in it is filtered out.</summary>
    private List<GridRange>? VisibleRowBands(GridRange range)
    {
        if (Workbook.GetSheet(range.Start.Sheet) is not { } sheet || sheet.FilterHiddenRows.Count == 0 && !sheet.IsFilterModeActive)
            return null;

        var hidden = sheet.FilterHiddenRows
            .Concat(sheet.IsFilterModeActive ? sheet.HiddenRows.Concat(sheet.GroupHiddenRows) : [])
            .Where(row => row >= range.Start.Row && row <= range.End.Row)
            .Distinct()
            .Order()
            .ToList();
        if (hidden.Count == 0)
            return null;

        var bands = new List<GridRange>();
        var bandStart = range.Start.Row;
        foreach (var row in hidden)
        {
            if (row > bandStart)
                bands.Add(RowBand(range, bandStart, row - 1));
            bandStart = row + 1;
        }

        if (bandStart <= range.End.Row)
            bands.Add(RowBand(range, bandStart, range.End.Row));
        return bands;
    }

    private static GridRange RowBand(GridRange range, uint startRow, uint endRow) =>
        new(
            new CellAddress(range.Start.Sheet, startRow, range.Start.Col),
            new CellAddress(range.Start.Sheet, endRow, range.End.Col));
}
