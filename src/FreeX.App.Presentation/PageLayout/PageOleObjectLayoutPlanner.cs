using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>One cached OLE preview in page coordinates, clipped to the page's body grid.</summary>
public sealed record PageOleObjectBlock(Guid Id, LayoutRect Bounds, OleObjectModel Model)
{
    public LayoutRect BodyClip { get; init; }
}

public static class PageOleObjectLayoutPlanner
{
    public static IReadOnlyList<PageOleObjectBlock> Build(
        IReadOnlyList<OleObjectModel> objects, Sheet sheet,
        IReadOnlyList<uint> pageRows, IReadOnlyList<uint> pageColumns,
        double gridLeft, double gridTop, PrintGridMeasurement measurement,
        double scaleRatio = 1, IReadOnlyList<uint>? bodyRows = null, IReadOnlyList<uint>? bodyColumns = null)
    {
        bodyRows ??= pageRows;
        bodyColumns ??= pageColumns;
        if (objects.Count == 0 || bodyRows.Count == 0 || bodyColumns.Count == 0 ||
            !double.IsFinite(scaleRatio) || scaleRatio <= 0)
            return [];

        var titleRows = pageRows.Count - bodyRows.Count;
        var titleColumns = pageColumns.Count - bodyColumns.Count;
        if (titleRows < 0 || titleColumns < 0)
            return [];
        var bodyLeft = gridLeft + measurement.ColumnOffset(titleColumns);
        var bodyTop = gridTop + measurement.RowOffset(titleRows);
        var clip = new LayoutRect(bodyLeft, bodyTop,
            measurement.ColumnOffset(titleColumns + bodyColumns.Count) - measurement.ColumnOffset(titleColumns),
            measurement.RowOffset(titleRows + bodyRows.Count) - measurement.RowOffset(titleRows));
        var pageX = ChartAnchorGeometry.ConvertColumnOffsetToGridSpace(sheet,
            ChartAnchorGeometry.SumColumnPixels(sheet, 1, bodyColumns[0] - 1));
        var pageY = ChartAnchorGeometry.ConvertRowOffsetToGridSpace(sheet,
            ChartAnchorGeometry.SumRowPixels(sheet, 1, bodyRows[0] - 1));
        var columns = new Dictionary<uint, double>();
        var rows = new Dictionary<uint, double>();

        double X(DrawingAnchorPoint point)
        {
            var col = point.Column + 1;
            if (!columns.TryGetValue(col, out var position))
                columns[col] = position = ChartAnchorGeometry.ConvertColumnOffsetToGridSpace(sheet,
                    ChartAnchorGeometry.SumColumnPixels(sheet, 1, col - 1));
            return bodyLeft + (position + point.ColumnOffsetEmu / 9525d - pageX) * scaleRatio;
        }

        double Y(DrawingAnchorPoint point)
        {
            var row = point.Row + 1;
            if (!rows.TryGetValue(row, out var position))
                rows[row] = position = ChartAnchorGeometry.ConvertRowOffsetToGridSpace(sheet,
                    ChartAnchorGeometry.SumRowPixels(sheet, 1, row - 1));
            return bodyTop + (position + point.RowOffsetEmu / 9525d - pageY) * scaleRatio;
        }

        var result = new List<PageOleObjectBlock>();
        foreach (var item in objects)
        {
            if (!item.IsVisible || !item.PrintObject || item.Anchor is not { } anchor ||
                anchor.From.Row >= CellAddress.MaxRow || anchor.To.Row >= CellAddress.MaxRow ||
                anchor.From.Column >= CellAddress.MaxCol || anchor.To.Column >= CellAddress.MaxCol)
                continue;
            var left = X(anchor.From);
            var top = Y(anchor.From);
            var right = X(anchor.To);
            var bottom = Y(anchor.To);
            if (!double.IsFinite(left) || !double.IsFinite(top) || !double.IsFinite(right) || !double.IsFinite(bottom) ||
                right <= left || bottom <= top || right <= clip.Left || left >= clip.Right ||
                bottom <= clip.Top || top >= clip.Bottom)
                continue;
            result.Add(new PageOleObjectBlock(item.Id, new LayoutRect(left, top, right - left, bottom - top), item)
            {
                BodyClip = clip
            });
        }
        return result;
    }
}
