using System.Runtime.CompilerServices;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Layout each sheet had when it was loaded from .xlsx that a save needs to match Excel, and which
/// loaded row each row came from (<see cref="SourceRows"/>), so Excel's own row attributes follow
/// their row through inserts, deletes and sorts.
/// </summary>
internal static class XlsxLoadedSheetLayout
{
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
        // One loaded cell per row. Inserts, deletes and sorts move cells, not copies of them, so
        // the same cell still on the same row shows the row itself was not moved, and the row a
        // loaded cell is on now is where its source row went.
        var witnesses = new Dictionary<uint, (uint Col, Cell Cell)>();
        foreach (var ((row, col), cell) in sheet.GetOccupiedCellMap())
        {
            if (!witnesses.TryGetValue(row, out var witness) || col < witness.Col)
            {
                witnesses[row] = (col, cell);
            }
        }

        RowWitnesses.AddOrUpdate(sheet, witnesses);
    }

    /// <summary>
    /// The loaded row each row of the sheet came from, for the save to copy Excel's own row
    /// attributes (auto-fit height, thickBot, ph) from: the row a loaded cell is on now came from
    /// that cell's row. While no loaded cell has moved, every row is its own source. Once rows
    /// have moved, a row with no loaded cell to show where it came from gets none (null), so an
    /// attribute never lands on a different row. Null for a sheet that was not loaded from .xlsx.
    /// </summary>
    public static Func<uint, uint?>? SourceRows(Sheet? sheet)
    {
        if (sheet is null || !RowWitnesses.TryGetValue(sheet, out var witnesses))
            return null;

        var currentRowOfCell = new Dictionary<Cell, uint>(ReferenceEqualityComparer.Instance);
        foreach (var ((row, _), cell) in sheet.GetOccupiedCellMap())
            currentRowOfCell.TryAdd(cell, row);

        var sourceOf = new Dictionary<uint, uint?>();
        var moved = false;
        foreach (var (sourceRow, witness) in witnesses)
        {
            if (!currentRowOfCell.TryGetValue(witness.Cell, out var currentRow))
                continue; // edited or cleared: says nothing about where its row went

            moved |= currentRow != sourceRow;
            // Two loaded rows' cells on one row (a sort can do that) leave it without a source.
            sourceOf[currentRow] = sourceOf.ContainsKey(currentRow) ? null : sourceRow;
        }

        if (!moved)
            return static row => row;

        return row => sourceOf.TryGetValue(row, out var sourceRow) ? sourceRow : null;
    }
}
