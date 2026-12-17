using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>
/// Excel's default print range (no print area set) covers the used cells AND every printable
/// drawing object: a sheet holding only a shape or chart still prints it, and an object lying
/// beyond the last used cell widens the printed range to include it. This computes that union.
/// </summary>
public static class PrintedObjectExtentPlanner
{
    // Guards the walk across row/column sizes for a malformed object size.
    private const int MaxWalkSteps = 20000;

    public static GridRange? ExtendUsedRange(Sheet sheet, GridRange? usedRange)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var result = usedRange;
        foreach (var extent in EnumerateObjectExtents(sheet))
        {
            var objectRange = new GridRange(
                new CellAddress(sheet.Id, extent.FirstRow, extent.FirstCol),
                new CellAddress(sheet.Id, extent.LastRow, extent.LastCol));
            result = result is { } current
                ? new GridRange(
                    new CellAddress(sheet.Id, Math.Min(current.Start.Row, objectRange.Start.Row), Math.Min(current.Start.Col, objectRange.Start.Col)),
                    new CellAddress(sheet.Id, Math.Max(current.End.Row, objectRange.End.Row), Math.Max(current.End.Col, objectRange.End.Col)))
                : objectRange;
        }

        return result;
    }

    private static IEnumerable<(uint FirstRow, uint FirstCol, uint LastRow, uint LastCol)> EnumerateObjectExtents(Sheet sheet)
    {
        foreach (var ole in sheet.OleObjects)
        {
            if (!ole.IsVisible || !ole.PrintObject || ole.Anchor is not { } anchor ||
                anchor.From.Row >= CellAddress.MaxRow || anchor.From.Column >= CellAddress.MaxCol ||
                anchor.To.Row >= CellAddress.MaxRow || anchor.To.Column >= CellAddress.MaxCol)
                continue;
            var firstRow = anchor.From.Row + 1;
            var firstCol = anchor.From.Column + 1;
            var lastRow = anchor.To.Row + 1;
            var lastCol = anchor.To.Column + 1;
            if (anchor.To.RowOffsetEmu == 0 && lastRow > firstRow) lastRow--;
            if (anchor.To.ColumnOffsetEmu == 0 && lastCol > firstCol) lastCol--;
            if (lastRow >= firstRow && lastCol >= firstCol)
                yield return (firstRow, firstCol, lastRow, lastCol);
        }
        foreach (var shape in sheet.DrawingShapes)
        {
            if (shape.IsVisible && shape.PrintObject &&
                TryAnchoredExtent(sheet, shape.Anchor, shape.AnchorOffsetX, shape.AnchorOffsetY, shape.Width, shape.Height, out var extent))
                yield return extent;
        }

        foreach (var picture in sheet.Pictures)
        {
            if (picture.IsVisible && picture.PrintObject &&
                TryAnchoredExtent(sheet, picture.Anchor, picture.AnchorOffsetX, picture.AnchorOffsetY, picture.Width, picture.Height, out var extent))
                yield return extent;
        }

        foreach (var textBox in sheet.TextBoxes)
        {
            if (textBox.IsVisible && textBox.PrintObject &&
                TryAnchoredExtent(sheet, textBox.Anchor, textBox.AnchorOffsetX, textBox.AnchorOffsetY, textBox.Width, textBox.Height, out var extent))
                yield return extent;
        }

        if (sheet.IsChartsheet)
            yield break;

        foreach (var chart in sheet.Charts)
        {
            if (!chart.IsVisible || !chart.PrintObject ||
                !double.IsFinite(chart.Left) || !double.IsFinite(chart.Top) ||
                !double.IsFinite(chart.Width) || !double.IsFinite(chart.Height))
                continue;

            // Chart positions are sheet-absolute, in the anchor convention ChartAnchorGeometry
            // documents (column width-in-characters * 8 per column; row heights in pixels).
            var (firstCol, colRemainder) = WalkColumns(sheet, 1, Math.Max(0, chart.Left), ChartColumnPixels);
            var (lastCol, _) = WalkColumns(sheet, firstCol, colRemainder + Math.Max(0, chart.Width), ChartColumnPixels);
            var (firstRow, rowRemainder) = WalkRows(sheet, 1, Math.Max(0, chart.Top));
            var (lastRow, _) = WalkRows(sheet, firstRow, rowRemainder + Math.Max(0, chart.Height));
            yield return (firstRow, firstCol, lastRow, lastCol);
        }
    }

    private static bool TryAnchoredExtent(
        Sheet sheet,
        CellAddress anchor,
        double offsetX,
        double offsetY,
        double width,
        double height,
        out (uint FirstRow, uint FirstCol, uint LastRow, uint LastCol) extent)
    {
        extent = default;
        if (anchor.Row == 0 || anchor.Col == 0 ||
            !double.IsFinite(offsetX) || !double.IsFinite(offsetY) ||
            !double.IsFinite(width) || !double.IsFinite(height))
            return false;

        var (lastCol, _) = WalkColumns(sheet, anchor.Col, Math.Max(0, offsetX) + Math.Max(0, width), GridColumnPixels);
        var (lastRow, _) = WalkRows(sheet, anchor.Row, Math.Max(0, offsetY) + Math.Max(0, height));
        extent = (anchor.Row, anchor.Col, lastRow, lastCol);
        return true;
    }

    private static double GridColumnPixels(Sheet sheet, uint column) =>
        ColumnWidthPixelMapper.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(column, sheet.DefaultColumnWidth));

    private static double ChartColumnPixels(Sheet sheet, uint column) =>
        sheet.ColumnWidths.GetValueOrDefault(column, sheet.DefaultColumnWidth) * 8;

    /// <summary>
    /// Starting at <paramref name="column"/>, finds the column a point <paramref name="distance"/>
    /// pixels further right falls in, and how far into that column it lands.
    /// </summary>
    private static (uint Column, double Remainder) WalkColumns(
        Sheet sheet, uint column, double distance, Func<Sheet, uint, double> columnPixels)
    {
        for (var step = 0; step < MaxWalkSteps && column < CellAddress.MaxCol; step++)
        {
            var size = sheet.IsColEffectivelyHidden(column) ? 0 : columnPixels(sheet, column);
            if (size > 0 && distance <= size)
                return (column, distance);
            distance -= size;
            column++;
        }

        return (column, 0);
    }

    private static (uint Row, double Remainder) WalkRows(Sheet sheet, uint row, double distance)
    {
        for (var step = 0; step < MaxWalkSteps && row < CellAddress.MaxRow; step++)
        {
            var size = sheet.IsRowEffectivelyHidden(row) ? 0 : sheet.RowHeights.GetValueOrDefault(row, sheet.DefaultRowHeight);
            if (size > 0 && distance <= size)
                return (row, distance);
            distance -= size;
            row++;
        }

        return (row, 0);
    }
}
