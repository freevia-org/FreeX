using System.Runtime.CompilerServices;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Layout each sheet had when it was loaded from .xlsx that a save needs to match Excel.
/// Row heights: a save restores a row Excel had
/// auto-fitted only while these are all still in place: inserting, deleting or sorting rows moves
/// heights to other row numbers, and a fixed-height row that lands on a source auto-fit row of the
/// same height must stay fixed.
/// </summary>
internal static class XlsxLoadedSheetLayout
{
    private static readonly ConditionalWeakTable<Sheet, Dictionary<uint, double>> Loaded = new();

    private static readonly ConditionalWeakTable<Sheet, Tuple<double, double>> DefaultColumnFileWidths = new();

    /// <summary>
    /// Remembers the width Excel wrote on the sheet's default-width columns (a grouped or hidden
    /// column), which depends on the default font and the display scaling Excel saved at.
    /// </summary>
    public static void CaptureDefaultColumnFileWidth(Sheet sheet, double fileWidth) =>
        DefaultColumnFileWidths.AddOrUpdate(sheet, Tuple.Create(sheet.DefaultColumnWidth, fileWidth));

    /// <summary>That width, while the sheet's default column width is still the one it was loaded with.</summary>
    public static bool TryGetDefaultColumnFileWidth(Sheet sheet, out double fileWidth)
    {
        fileWidth = 0;
        if (!DefaultColumnFileWidths.TryGetValue(sheet, out var captured) || captured.Item1 != sheet.DefaultColumnWidth)
            return false;
        fileWidth = captured.Item2;
        return true;
    }

    private static readonly ConditionalWeakTable<Sheet, Tuple<double, double>> NaturalDefaultRowHeights = new();

    /// <summary>Remembers the natural default row height Excel wrote, in points.</summary>
    public static void CaptureNaturalDefaultRowHeight(Sheet sheet, double points) =>
        NaturalDefaultRowHeights.AddOrUpdate(sheet, Tuple.Create(sheet.DefaultRowHeight, points));

    /// <summary>That height, while the sheet's default row height is still the one it was loaded with.</summary>
    public static double? TryGetNaturalDefaultRowHeight(Sheet sheet) =>
        NaturalDefaultRowHeights.TryGetValue(sheet, out var captured) && captured.Item1 == sheet.DefaultRowHeight
            ? captured.Item2
            : null;

    private static readonly ConditionalWeakTable<Sheet, Dictionary<uint, (uint Col, Cell Cell)>> RowWitnesses = new();

    public static void Capture(Sheet sheet)
    {
        Loaded.AddOrUpdate(sheet, new Dictionary<uint, double>(sheet.RowHeights));

        // One loaded cell per sized row. Inserts, deletes and sorts move cells, not copies of
        // them, so the same cell still on the same row shows the row itself was not moved.
        var witnesses = new Dictionary<uint, (uint Col, Cell Cell)>();
        foreach (var ((row, col), cell) in sheet.GetOccupiedCellMap())
        {
            if (sheet.RowHeights.ContainsKey(row) &&
                (!witnesses.TryGetValue(row, out var witness) || col < witness.Col))
            {
                witnesses[row] = (col, cell);
            }
        }

        RowWitnesses.AddOrUpdate(sheet, witnesses);
    }

    /// <summary>
    /// True when every height the sheet was loaded with is still on the same row. Heights added
    /// since (a row resized in FreeX, or fitted to a larger font on open) don't count.
    /// </summary>
    public static bool AreInPlace(Sheet? sheet)
    {
        if (sheet is null || !Loaded.TryGetValue(sheet, out var loaded))
            return false;

        foreach (var (row, height) in loaded)
        {
            if (!sheet.RowHeights.TryGetValue(row, out var current) || current != height)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Which rows a save may match with the same source row. While every loaded height is in place,
    /// all of them. Once an insert, delete or sort has moved heights, only a row that still has the
    /// height it was loaded with and still holds the same loaded cell: the rows above an inserted
    /// row keep Excel's auto-fit, and a row that another row moved onto is never matched.
    /// </summary>
    public static Func<uint, bool> RowsInPlace(Sheet? sheet)
    {
        if (sheet is null || !Loaded.TryGetValue(sheet, out var loaded))
            return static _ => false;
        if (AreInPlace(sheet))
            return static _ => true;
        if (!RowWitnesses.TryGetValue(sheet, out var witnesses))
            return static _ => false;

        return row =>
            loaded.TryGetValue(row, out var height) &&
            sheet.RowHeights.TryGetValue(row, out var current) && current == height &&
            witnesses.TryGetValue(row, out var witness) &&
            ReferenceEquals(sheet.GetCell(row, witness.Col), witness.Cell);
    }
}
