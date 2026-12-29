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
            foreach (var (_, cell) in sheet.EnumerateCells())
            {
                if (!workbook.IsTableStyleOverlay(cell.StyleId) ||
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
            foreach (var ((row, col), styleId) in sheet.GetStyleOnlyEntries().ToList())
            {
                if (!workbook.IsTableStyleOverlay(styleId) ||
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
