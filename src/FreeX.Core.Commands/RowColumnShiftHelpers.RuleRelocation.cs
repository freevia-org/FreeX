using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Moves the part of a CF/DV rule's ranges that lies inside a relocated cell region together with the cells,
/// splitting a rule that only partly overlaps the region (Excel: cutting A1:A3 out of a rule on A1:A10 leaves
/// the rule on A4:A10 and gives the moved cells their own coverage at the destination).
/// </summary>
internal static partial class RowColumnShiftHelpers
{
    /// <summary>
    /// Relocates rules for a same-sheet cut/move: <paramref name="source"/> moves to <paramref name="destination"/>.
    /// </summary>
    internal static void RelocateRulesForMove(Sheet sheet, GridRange source, CellAddress destination)
    {
        var dRow = (long)destination.Row - source.Start.Row;
        var dCol = (long)destination.Col - source.Start.Col;
        if (dRow == 0 && dCol == 0)
            return;

        RelocateRules(sheet, source, dRow, dCol);
    }

    /// <summary>
    /// Insert Cells / Shift Right: the band's cells (rows <paramref name="bandStartRow"/>..<paramref name="bandEndRow"/>,
    /// columns <paramref name="insertBeforeCol"/> to the sheet edge) move right by <paramref name="count"/>; the vacated
    /// cells take the coverage of the cell to their left (Excel's default "format same as left").
    /// </summary>
    internal static void RelocateRulesForInsertShiftRight(
        Sheet sheet, uint bandStartRow, uint bandEndRow, uint insertBeforeCol, uint count)
    {
        var region = new GridRange(
            new CellAddress(sheet.Id, bandStartRow, insertBeforeCol),
            new CellAddress(sheet.Id, bandEndRow, CellAddress.MaxCol));
        RelocateRules(sheet, region, 0, count, vacated: (range) =>
        {
            if (insertBeforeCol <= 1)
                return null;
            // The part of the range occupying the column just left of the insertion point, over the band's rows.
            var neighbour = new GridRange(
                new CellAddress(sheet.Id, bandStartRow, insertBeforeCol - 1),
                new CellAddress(sheet.Id, bandEndRow, insertBeforeCol - 1));
            if (!GridRange.TryIntersect(range, neighbour, out var hit))
                return null;
            return new GridRange(
                new CellAddress(sheet.Id, hit.Start.Row, insertBeforeCol),
                new CellAddress(sheet.Id, hit.End.Row, Math.Min(insertBeforeCol + count - 1, CellAddress.MaxCol)));
        });
    }

    /// <summary>
    /// Insert Cells / Shift Down: the band's cells (columns <paramref name="bandStartCol"/>..<paramref name="bandEndCol"/>,
    /// rows <paramref name="insertBeforeRow"/> to the sheet edge) move down by <paramref name="count"/>; the vacated
    /// cells take the coverage of the cell above ("format same as above").
    /// </summary>
    internal static void RelocateRulesForInsertShiftDown(
        Sheet sheet, uint bandStartCol, uint bandEndCol, uint insertBeforeRow, uint count)
    {
        var region = new GridRange(
            new CellAddress(sheet.Id, insertBeforeRow, bandStartCol),
            new CellAddress(sheet.Id, CellAddress.MaxRow, bandEndCol));
        RelocateRules(sheet, region, count, 0, vacated: (range) =>
        {
            if (insertBeforeRow <= 1)
                return null;
            var neighbour = new GridRange(
                new CellAddress(sheet.Id, insertBeforeRow - 1, bandStartCol),
                new CellAddress(sheet.Id, insertBeforeRow - 1, bandEndCol));
            if (!GridRange.TryIntersect(range, neighbour, out var hit))
                return null;
            return new GridRange(
                new CellAddress(sheet.Id, insertBeforeRow, hit.Start.Col),
                new CellAddress(sheet.Id, Math.Min(insertBeforeRow + count - 1, CellAddress.MaxRow), hit.End.Col));
        });
    }

    private static void RelocateRules(
        Sheet sheet, GridRange region, long dRow, long dCol,
        Func<GridRange, GridRange?>? vacated = null)
    {
        var dvChanged = false;
        foreach (var rule in sheet.DataValidations)
        {
            var original = new List<GridRange>(1 + rule.AdditionalRanges.Count) { rule.AppliesTo };
            original.AddRange(rule.AdditionalRanges);
            var relocated = RelocateRanges(original, region, dRow, dCol, vacated);
            if (relocated is null)
                continue;

            rule.AppliesTo = relocated[0];
            rule.AdditionalRanges.Clear();
            rule.AdditionalRanges.AddRange(relocated.Skip(1));
            dvChanged = true;
        }

        if (dvChanged)
            sheet.DataValidations.NotifyRulesChanged();

        var cfChanged = false;
        foreach (var rule in sheet.ConditionalFormats)
        {
            var original = rule.AllRanges.ToList();
            var relocated = RelocateRanges(original, region, dRow, dCol, vacated);
            if (relocated is null)
                continue;

            rule.AppliesTo = relocated[0];
            rule.AdditionalRanges = relocated.Count > 1 ? relocated.Skip(1).ToList() : null;
            cfChanged = true;
        }

        if (cfChanged)
            sheet.ConditionalFormats.NotifyRulesChanged();
    }

    /// <summary>Returns the rule's new range list, or null when the region does not touch it.</summary>
    private static List<GridRange>? RelocateRanges(
        List<GridRange> ranges, GridRange region, long dRow, long dCol, Func<GridRange, GridRange?>? vacated)
    {
        var pieces = new List<GridRange>();
        var touched = false;
        foreach (var range in ranges)
        {
            if (!GridRange.TryIntersect(range, region, out var inside))
            {
                pieces.Add(range);
                continue;
            }

            touched = true;
            pieces.AddRange(SubtractRange(range, inside));
            var moved = TryTranslate(inside, dRow, dCol);
            if (moved is not null)
                pieces.Add(moved.Value);
            if (vacated?.Invoke(range) is { } fill)
                pieces.Add(fill);
        }

        if (!touched)
            return null;

        var coalesced = Coalesce(pieces);
        if (coalesced.Count == 0)
            return null;

        return coalesced.SequenceEqual(ranges) ? null : coalesced;
    }

    private static GridRange? TryTranslate(GridRange range, long dRow, long dCol)
    {
        var startRow = range.Start.Row + dRow;
        var startCol = range.Start.Col + dCol;
        var endRow = Math.Min(range.End.Row + dRow, (long)CellAddress.MaxRow);
        var endCol = Math.Min(range.End.Col + dCol, (long)CellAddress.MaxCol);
        if (startRow < 1 || startCol < 1 || startRow > endRow || startCol > endCol)
            return null;

        return new GridRange(
            new CellAddress(range.Start.Sheet, (uint)startRow, (uint)startCol),
            new CellAddress(range.End.Sheet, (uint)endRow, (uint)endCol));
    }

    /// <summary>The parts of <paramref name="range"/> outside <paramref name="cut"/> (which lies inside it).</summary>
    private static List<GridRange> SubtractRange(GridRange range, GridRange cut)
    {
        var sheet = range.Start.Sheet;
        var result = new List<GridRange>(4);
        if (range.Start.Row < cut.Start.Row)
            result.Add(Rect(sheet, range.Start.Row, range.Start.Col, cut.Start.Row - 1, range.End.Col));
        if (range.End.Row > cut.End.Row)
            result.Add(Rect(sheet, cut.End.Row + 1, range.Start.Col, range.End.Row, range.End.Col));
        if (range.Start.Col < cut.Start.Col)
            result.Add(Rect(sheet, cut.Start.Row, range.Start.Col, cut.End.Row, cut.Start.Col - 1));
        if (range.End.Col > cut.End.Col)
            result.Add(Rect(sheet, cut.Start.Row, cut.End.Col + 1, cut.End.Row, range.End.Col));
        return result;
    }

    private static GridRange Rect(SheetId sheet, uint r1, uint c1, uint r2, uint c2) =>
        new(new CellAddress(sheet, r1, c1), new CellAddress(sheet, r2, c2));

    internal static List<GridRange> CoalesceRuleRanges(List<GridRange> ranges) => Coalesce(ranges);

    /// <summary>Merges ranges that share an exact row span or column span and touch or overlap.</summary>
    private static List<GridRange> Coalesce(List<GridRange> ranges)
    {
        var list = ranges.Distinct().ToList();
        var merged = true;
        while (merged)
        {
            merged = false;
            for (var i = 0; i < list.Count && !merged; i++)
            {
                for (var j = i + 1; j < list.Count && !merged; j++)
                {
                    if (TryMerge(list[i], list[j], out var union))
                    {
                        list[i] = union;
                        list.RemoveAt(j);
                        merged = true;
                    }
                }
            }
        }

        return list;
    }

    private static bool TryMerge(GridRange a, GridRange b, out GridRange union)
    {
        union = default;
        if (a.Start.Col == b.Start.Col && a.End.Col == b.End.Col &&
            a.Start.Row <= b.End.Row + 1 && b.Start.Row <= a.End.Row + 1)
        {
            union = Rect(a.Start.Sheet, Math.Min(a.Start.Row, b.Start.Row), a.Start.Col, Math.Max(a.End.Row, b.End.Row), a.End.Col);
            return true;
        }

        if (a.Start.Row == b.Start.Row && a.End.Row == b.End.Row &&
            a.Start.Col <= b.End.Col + 1 && b.Start.Col <= a.End.Col + 1)
        {
            union = Rect(a.Start.Sheet, a.Start.Row, Math.Min(a.Start.Col, b.Start.Col), a.End.Row, Math.Max(a.End.Col, b.End.Col));
            return true;
        }

        return false;
    }
}
