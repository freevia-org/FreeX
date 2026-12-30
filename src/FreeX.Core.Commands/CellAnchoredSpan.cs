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
    /// <summary>
    /// How far the object's cells reach, when that is not its size: a shape loaded with its size
    /// from its xfrm extent, which can be a pixel or more off its markers (Excel sizes it in points
    /// over rows it draws in whole pixels). Whether a delete covers it goes by its markers, as in
    /// Excel: a shape on rows 2:4 whose extent is a pixel past them is deleted with rows 2:4, and
    /// one whose to marker is a pixel into row 5 is kept.
    /// </summary>
    public double? CoverWidth { get; init; }

    /// <summary>See <see cref="CoverWidth"/>.</summary>
    public double? CoverHeight { get; init; }

    /// <summary>The object's <see cref="IDrawingHiddenEdgeSpan.HiddenColumnsAtRightEdge"/> before the edit.</summary>
    public uint HiddenColumnsAtEdge { get; init; }

    /// <summary>The object's <see cref="IDrawingHiddenEdgeSpan.HiddenRowsAtBottomEdge"/> before the edit.</summary>
    public uint HiddenRowsAtEdge { get; init; }

    // The first column (row) after the object's far edge, when the edge falls on a cell boundary:
    // where the hidden ones it spans at that edge start.
    private uint? ColumnEdgeStart { get; init; }
    private uint? RowEdgeStart { get; init; }

    public static CellAnchoredSpan? Capture(
        Sheet sheet, ChartDrawingAnchorKind kind, CellAddress anchor, double offsetX, double offsetY, double width, double height,
        IDrawingHiddenEdgeSpan? hiddenEdge = null)
    {
        if (kind == ChartDrawingAnchorKind.Absolute)
            return null;

        var columnSizes = Sizes(sheet, anchor.Col, offsetX + width, columns: true);
        var rowSizes = Sizes(sheet, anchor.Row, offsetY + height, columns: false);
        return new CellAnchoredSpan(kind, offsetX, offsetY, width, height, columnSizes, rowSizes)
        {
            HiddenColumnsAtEdge = hiddenEdge?.HiddenColumnsAtRightEdge ?? 0,
            HiddenRowsAtEdge = hiddenEdge?.HiddenRowsAtBottomEdge ?? 0,
            ColumnEdgeStart = EdgeStart(anchor.Col, columnSizes, offsetX + width),
            RowEdgeStart = EdgeStart(anchor.Row, rowSizes, offsetY + height),
        };
    }

    /// <summary>
    /// The hidden columns (rows) at the object's far edge that it spans after
    /// <paramref name="count"/> of them are inserted or deleted from <paramref name="start"/>, and
    /// how many inserted ones land inside it. Checked in Excel, with a shape over B:C and C hidden:
    /// deleting C leaves it spanning no hidden column (with C:D hidden, the old D does not join
    /// it); inserting at C puts the new, visible column inside it, before the hidden one, so it
    /// grows by that column; inserting at D, after the hidden column, leaves it as it was.
    /// </summary>
    public (uint HiddenAtEdge, uint InsertedInside) HiddenEdgeAfter(bool columns, bool insert, uint start, uint count)
    {
        var hidden = columns ? HiddenColumnsAtEdge : HiddenRowsAtEdge;
        if (hidden == 0 || (columns ? ColumnEdgeStart : RowEdgeStart) is not { } edge)
            return (hidden, 0);

        var last = edge + hidden - 1;
        if (insert)
        {
            // Inserted cells are visible: those at or inside the run join the object, and only the
            // hidden ones after them are still at its edge.
            return start >= edge && start <= last ? (last - start + 1, count) : (hidden, 0);
        }

        var end = start + count - 1;
        var deleted = start <= last && end >= edge ? Math.Min(end, last) - Math.Max(start, edge) + 1 : 0;
        return (hidden - deleted, 0);
    }

    private static uint? EdgeStart(uint anchorIndex, double[] sizes, double extent)
    {
        double total = 0;
        for (var i = 0; i < sizes.Length; i++)
        {
            total += sizes[i];
            if (sizes[i] > 0 && Math.Abs(total - extent) <= 0.01)
                return anchorIndex + (uint)i + 1;
        }

        return null;
    }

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

        // The band covers the object's first row or column, and all of it when its cells end
        // within the band (see CoverWidth).
        var cover = columns ? CoverWidth : CoverHeight;
        if (offset + (cover ?? size) <= bandBottom + 0.01)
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
