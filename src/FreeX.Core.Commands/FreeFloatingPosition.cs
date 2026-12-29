using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Where a "don't move or size with cells" picture, shape or text box sits, in sheet pixels, before
/// a row or column shift. Checked in Excel: such an object keeps its place on the sheet when rows or
/// columns are inserted or deleted, and its anchor cell is re-derived from the new row heights and
/// column widths. Keeping the old anchor cell instead moves it whenever the rows or columns that
/// shifted under it have other sizes.
/// </summary>
internal readonly record struct FreeFloatingPosition(double X, double Y, double OffsetX, double OffsetY)
{
    public static FreeFloatingPosition? Capture(Sheet sheet, ChartDrawingAnchorKind kind, CellAddress anchor, double offsetX, double offsetY) =>
        kind == ChartDrawingAnchorKind.Absolute
            ? new FreeFloatingPosition(
                PixelsBefore(sheet, anchor.Col, columns: true) + offsetX,
                PixelsBefore(sheet, anchor.Row, columns: false) + offsetY,
                offsetX,
                offsetY)
            : null;

    /// <summary>
    /// The anchor cell and offsets that put the object back on its pixels after the shift, or null
    /// when its (unchanged) anchor still does.
    /// </summary>
    public (CellAddress Anchor, double OffsetX, double OffsetY)? Relocate(Sheet sheet, CellAddress anchor)
    {
        var x = PixelsBefore(sheet, anchor.Col, columns: true) + OffsetX;
        var y = PixelsBefore(sheet, anchor.Row, columns: false) + OffsetY;
        if (Math.Abs(x - X) < 0.001 && Math.Abs(y - Y) < 0.001)
            return null;

        // Only the axis that moved is located again, so the other keeps its cell and offset exactly.
        var (column, columnOffset) = Math.Abs(x - X) < 0.001 ? (anchor.Col, OffsetX) : Locate(sheet, X, columns: true);
        var (row, rowOffset) = Math.Abs(y - Y) < 0.001 ? (anchor.Row, OffsetY) : Locate(sheet, Y, columns: false);
        return (new CellAddress(anchor.Sheet, row, column), columnOffset, rowOffset);
    }

    // Measured the way the drawing code measures cells (XlsxWorksheetChartWriter,
    // WorksheetMetricSpanCalculator): a column is its width in Excel pixels (width * 7 + 5), a row its height, hidden ones 0.
    private static double Size(Sheet sheet, uint index, bool columns) => columns
        ? sheet.IsColEffectivelyHidden(index) ? 0 : ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(index, sheet.DefaultColumnWidth))
        : sheet.IsRowEffectivelyHidden(index) ? 0 : sheet.RowHeights.GetValueOrDefault(index, sheet.DefaultRowHeight);

    // Pixels from the sheet's edge to the start of 1-based cell `index`.
    private static double PixelsBefore(Sheet sheet, uint index, bool columns)
    {
        double total = 0;
        for (uint before = 1; before < index; before++)
            total += Size(sheet, before, columns);
        return total;
    }

    // The 1-based cell holding `pixels`, and the distance into it.
    private static (uint Index, double Offset) Locate(Sheet sheet, double pixels, bool columns)
    {
        var limit = columns ? 16384u : 1048576u;
        uint index = 1;
        var remaining = Math.Max(0, pixels);
        while (index < limit)
        {
            var size = Size(sheet, index, columns);
            // A point within a hair of a cell's far edge is at the next cell's start.
            if (remaining < size - 0.001)
                break;
            remaining -= size;
            index++;
        }

        return (index, remaining);
    }
}
