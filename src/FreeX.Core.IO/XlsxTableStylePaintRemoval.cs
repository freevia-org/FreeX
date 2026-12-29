using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Excel draws a table's style (header, banding, borders) itself and never stores it on the cells.
/// FreeX paints it onto the cells to render it (<c>StructuredTableStyleService</c>), marking each painted
/// style in <see cref="Workbook.IsTableStyleOverlay"/> with the cell's own style underneath. For an xlsx
/// save, and for the loaded-package snapshot a save is compared with, every cell still carrying such a
/// painted style shows its own style instead, so a sheet FreeX rewrites (after an insert, a sort, a
/// table resize) keeps its table style dynamic, as Excel does, instead of fixing it as direct formatting.
/// A cell the user formatted after the paint has a style of its own and is left as it is.
/// <para>
/// Only a cell inside a table is unpainted. Checked in Excel: Convert to Range, and copying part of a
/// table elsewhere, turn the table's look into direct formatting on those cells, so a painted style
/// on a cell outside every table is saved as it is. (Copying a whole table makes a new table, whose
/// cells are inside it.)
/// </para>
/// </summary>
internal static class XlsxTableStylePaintRemoval
{
    public static IDisposable? Apply(Workbook workbook)
    {
        if (!workbook.AnyTableStyleOverlays())
            return null;

        List<(Cell Cell, StyleId Painted)>? painted = null;
        foreach (var sheet in workbook.Sheets)
        {
            if (sheet.StructuredTables.Count == 0)
                continue;

            foreach (var (address, cell) in sheet.EnumerateCells())
            {
                if (!InsideATable(sheet, address.Row, address.Col) ||
                    !workbook.IsTableStyleOverlay(cell.StyleId) ||
                    workbook.GetStyle(cell.StyleId).TableStyleBase is not { } own)
                {
                    continue;
                }

                (painted ??= []).Add((cell, cell.StyleId));
                cell.StyleId = own;
            }
        }

        // An empty cell can carry a painted style as a style-only entry, such as the format a row
        // inserted in a table takes from the row above.
        List<(Sheet Sheet, uint Row, uint Col, StyleId Painted)>? paintedStyleOnly = null;
        foreach (var sheet in workbook.Sheets)
        {
            if (sheet.StructuredTables.Count == 0)
                continue;

            foreach (var ((row, col), styleId) in sheet.GetStyleOnlyEntries().ToList())
            {
                if (!InsideATable(sheet, row, col) ||
                    !workbook.IsTableStyleOverlay(styleId) ||
                    workbook.GetStyle(styleId).TableStyleBase is not { } own)
                {
                    continue;
                }

                (paintedStyleOnly ??= []).Add((sheet, row, col, styleId));
                if (own == StyleId.Default)
                    sheet.ClearStyleOnly(row, col);
                else
                    sheet.SetStyleOnly(row, col, own);
            }
        }

        return painted is null && paintedStyleOnly is null ? null : new Restore(painted, paintedStyleOnly);
    }

    private static bool InsideATable(Sheet sheet, uint row, uint col)
    {
        foreach (var table in sheet.StructuredTables)
        {
            var range = table.Range;
            if (range.Start.Sheet == sheet.Id &&
                row >= range.Start.Row && row <= range.End.Row &&
                col >= range.Start.Col && col <= range.End.Col)
            {
                return true;
            }
        }

        return false;
    }

    private sealed class Restore(
        List<(Cell Cell, StyleId Painted)>? painted,
        List<(Sheet Sheet, uint Row, uint Col, StyleId Painted)>? paintedStyleOnly) : IDisposable
    {
        public void Dispose()
        {
            foreach (var (cell, style) in painted ?? [])
                cell.StyleId = style;
            foreach (var (sheet, row, col, style) in paintedStyleOnly ?? [])
                sheet.SetStyleOnly(row, col, style);
        }
    }
}
