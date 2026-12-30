namespace FreeX.Core.Model;

/// <summary>
/// Excel anchors a shape rotated by 45 to 135 degrees (or 225 to 315) by its rectangle turned a
/// quarter about its centre: the anchor's box is as wide as the shape is high and as high as it is
/// wide, with the same centre. This holds for two-cell, one-cell and absolute anchors alike.
/// Checked in Excel over COM: a 150 x 45 point rectangle rotated 90 degrees at (100, 390) is anchored
/// from (152.5, 337.5) over 45 x 150, and reports Left 100, Top 390, Width 150, Height 45.
/// The model keeps the shape's own (unturned) rectangle; this converts between the two. The same
/// turn takes a box back to its shape.
/// </summary>
internal static class DrawingQuarterTurn
{
    private const uint MaxColumn = 16384;
    private const uint MaxRow = 1048576;

    public static bool Applies(double rotationDegrees)
    {
        if (!double.IsFinite(rotationDegrees))
            return false;
        var rotation = ((rotationDegrees % 180) + 180) % 180;
        return rotation is >= 45 and < 135;
    }

    public static (CellAddress Anchor, double OffsetX, double OffsetY, double Width, double Height) Turn(
        Sheet sheet,
        CellAddress anchor,
        double offsetX,
        double offsetY,
        double width,
        double height)
    {
        var left = SumColumnPixels(sheet, anchor.Col > 0 ? anchor.Col - 1 : 0) + offsetX;
        var top = SumRowPixels(sheet, anchor.Row > 0 ? anchor.Row - 1 : 0) + offsetY;
        var (column, columnOffset) = LocateColumn(sheet, Math.Max(0, left + (width - height) / 2));
        var (row, rowOffset) = LocateRow(sheet, Math.Max(0, top + (height - width) / 2));
        return (new CellAddress(anchor.Sheet, row, column), columnOffset, rowOffset, height, width);
    }

    /// <summary>
    /// Whether the turned box would start above row 1 or left of column A, where <see cref="Turn"/>
    /// clamps it, so turning it back would not give the object again. Excel never keeps such an
    /// object: it shrinks the shape until its box starts at row 1.
    /// </summary>
    public static bool IsClamped(Sheet sheet, CellAddress anchor, double offsetX, double offsetY, double width, double height, bool absolute)
    {
        var left = (absolute ? 0 : SumColumnPixels(sheet, anchor.Col > 0 ? anchor.Col - 1 : 0)) + offsetX;
        var top = (absolute ? 0 : SumRowPixels(sheet, anchor.Row > 0 ? anchor.Row - 1 : 0)) + offsetY;
        return left + (width - height) / 2 < 0 || top + (height - width) / 2 < 0;
    }

    /// <summary>The same turn for an absolute anchor, whose offsets are sheet pixels.</summary>
    public static (double OffsetX, double OffsetY, double Width, double Height) TurnAbsolute(
        double offsetX,
        double offsetY,
        double width,
        double height) =>
        (Math.Max(0, offsetX + (width - height) / 2), Math.Max(0, offsetY + (height - width) / 2), height, width);

    private static double ColumnPixels(Sheet sheet, uint column) =>
        sheet.IsColEffectivelyHidden(column)
            ? 0
            : ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(column, sheet.DefaultColumnWidth));

    private static double RowPixels(Sheet sheet, uint row) =>
        sheet.IsRowEffectivelyHidden(row) ? 0 : sheet.RowHeights.GetValueOrDefault(row, sheet.DefaultRowHeight);

    private static double SumColumnPixels(Sheet sheet, uint count)
    {
        double total = 0;
        for (var column = 1u; column <= count; column++)
            total += ColumnPixels(sheet, column);
        return total;
    }

    private static double SumRowPixels(Sheet sheet, uint count)
    {
        double total = 0;
        for (var row = 1u; row <= count; row++)
            total += RowPixels(sheet, row);
        return total;
    }

    private static (uint Column, double Offset) LocateColumn(Sheet sheet, double pixels)
    {
        uint column = 1;
        double left = 0;
        while (column < MaxColumn)
        {
            var width = ColumnPixels(sheet, column);
            if (left + width > pixels)
                break;
            left += width;
            column++;
        }

        return (column, pixels - left);
    }

    private static (uint Row, double Offset) LocateRow(Sheet sheet, double pixels)
    {
        uint row = 1;
        double top = 0;
        while (row < MaxRow)
        {
            var height = RowPixels(sheet, row);
            if (top + height > pixels)
                break;
            top += height;
            row++;
        }

        return (row, pixels - top);
    }
}
