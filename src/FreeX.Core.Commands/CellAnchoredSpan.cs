using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// The cells a picture, shape or text box that moves with cells covers, measured before a row or
/// column delete, so the delete can shrink or move it the way Excel does. Checked in Excel:
/// <list type="bullet">
/// <item>Deleting rows or columns that hold only part of such an object keeps it. Its near edge
/// moves to where the deleted band started; a "move and size with cells" object loses the part
/// that was inside the band, a "move but don't size" one keeps its size.</item>
/// <item>Deleting every row or column under it removes a "move and size with cells" object; a
/// "move but don't size" one is kept, at the band's start.</item>
/// </list>
/// The sizes are captured up front because the delete has already dropped the deleted rows' and
/// columns' sizes by the time drawings are shifted.
/// </summary>
internal sealed record CellAnchoredSpan(
    ChartDrawingAnchorKind Kind,
    double OffsetX,
    double OffsetY,
    double Width,
    double Height,
    double[] ColumnSizes,
    double[] RowSizes)
{
    public static CellAnchoredSpan? Capture(
        Sheet sheet, ChartDrawingAnchorKind kind, CellAddress anchor, double offsetX, double offsetY, double width, double height) =>
        kind == ChartDrawingAnchorKind.Absolute
            ? null
            : new CellAnchoredSpan(
                kind, offsetX, offsetY, width, height,
                Sizes(sheet, anchor.Col, offsetX + width, columns: true),
                Sizes(sheet, anchor.Row, offsetY + height, columns: false));

    /// <summary>
    /// Where the object lands on one axis after <paramref name="count"/> rows or columns from
    /// <paramref name="start"/> are deleted, or null when the delete removes it.
    /// </summary>
    public (uint Index, double Offset, double Size)? AfterDelete(bool columns, uint anchorIndex, uint start, uint count)
    {
        var offset = columns ? OffsetX : OffsetY;
        var size = columns ? Width : Height;
        var end = start + count - 1;
        if (end < anchorIndex)
            return (anchorIndex - count, offset, size);

        var sizes = columns ? ColumnSizes : RowSizes;
        var bottom = offset + size;
        var bandBottom = Position(sizes, anchorIndex, end + 1);
        var sizesWithCells = Kind == ChartDrawingAnchorKind.TwoCell;
        if (start > anchorIndex)
        {
            var bandTop = Position(sizes, anchorIndex, start);
            var inside = Math.Max(0, Math.Min(bottom, bandBottom) - Math.Max(offset, bandTop));
            return (anchorIndex, offset, sizesWithCells ? size - inside : size);
        }

        // The band covers the object's first row or column.
        if (bottom <= bandBottom + 0.001)
            return sizesWithCells ? null : (start, 0, size);

        var cut = Math.Max(0, bandBottom - offset);
        return (start, 0, sizesWithCells ? size - cut : size);
    }

    // Pixels from the start of cell `anchorIndex` to the start of cell `index` (index >= anchorIndex).
    private static double Position(double[] sizes, uint anchorIndex, uint index)
    {
        var cells = index - anchorIndex;
        if (cells > sizes.Length)
            return double.PositiveInfinity;
        double total = 0;
        for (var i = 0; i < cells; i++)
            total += sizes[i];
        return total;
    }

    // Measured the way the drawing code measures cells (see FreeFloatingPosition): a column is its
    // width in Excel pixels (width * 7 + 5), a row its height, hidden ones 0. Enough cells to reach the far edge.
    private static double[] Sizes(Sheet sheet, uint start, double extent, bool columns)
    {
        var limit = columns ? 16384u : 1048576u;
        var sizes = new List<double>();
        double total = 0;
        for (var index = start; index <= limit && (total < extent || sizes.Count == 0) && sizes.Count < 100_000; index++)
        {
            var size = columns
                ? sheet.IsColEffectivelyHidden(index) ? 0 : ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(index, sheet.DefaultColumnWidth))
                : sheet.IsRowEffectivelyHidden(index) ? 0 : sheet.RowHeights.GetValueOrDefault(index, sheet.DefaultRowHeight);
            sizes.Add(size);
            total += size;
        }

        return [.. sizes];
    }
}
