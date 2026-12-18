using FreeX.Core.Model;
using FreeX.Core.Commands;
using FreeX.App.Presentation.Drawing;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>One legacy form control in page coordinates, clipped to the page's body grid.</summary>
public sealed record PageFormControlBlock(LayoutRect Bounds, FormControlModel Model, string? SelectedText, IReadOnlyList<string> Items)
{
    public LayoutRect BodyClip { get; init; }
    public double Scale { get; init; } = 1;
    public int FirstItemIndex { get; init; } = 1;
}

public static class PageFormControlLayoutPlanner
{
    public static IReadOnlyList<PageFormControlBlock> Build(
        IReadOnlyList<FormControlModel> objects, Sheet sheet, Workbook workbook,
        IReadOnlyList<uint> pageRows, IReadOnlyList<uint> pageColumns,
        double gridLeft, double gridTop, PrintGridMeasurement measurement,
        double scaleRatio = 1, IReadOnlyList<uint>? bodyRows = null, IReadOnlyList<uint>? bodyColumns = null)
    {
        if (objects.Count == 0) return [];
        FormControlInteractionService.SyncControlsFromLinkedCells(sheet, workbook);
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
        var titleColumnIndexes = Enumerable.Range(0, titleColumns).ToDictionary(i => pageColumns[i], i => i);
        var titleRowIndexes = Enumerable.Range(0, titleRows).ToDictionary(i => pageRows[i], i => i);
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

        var result = new List<PageFormControlBlock>();
        foreach (var item in objects)
        {
            if (!FormControlRenderPlanner.IsRenderable(item.Kind) ||
                !FormControlRenderPlanner.TryCreateAnchorRange(item, out var anchor) || anchor is null ||
                anchor.From.Row >= CellAddress.MaxRow || anchor.To.Row >= CellAddress.MaxRow ||
                anchor.From.Column >= CellAddress.MaxCol || anchor.To.Column >= CellAddress.MaxCol)
                continue;
            // Whole-cell anchors include the final cell, as on the worksheet.
            if (item.AnchorOffsets is null)
                anchor = anchor with { To = new DrawingAnchorPoint(
                    Math.Min(CellAddress.MaxCol, anchor.To.Column + 1), 0,
                    Math.Min(CellAddress.MaxRow, anchor.To.Row + 1), 0) };
            var left = X(anchor.From);
            var top = Y(anchor.From);
            var right = X(anchor.To);
            var bottom = Y(anchor.To);
            var clipForControl = clip;
            if (titleColumnIndexes.TryGetValue(anchor.From.Column + 1, out var titleColumn))
            {
                var shift = gridLeft + measurement.ColumnOffset(titleColumn) + anchor.From.ColumnOffsetEmu / 9525d * scaleRatio - left;
                left += shift;
                right += shift;
                clipForControl = clipForControl with
                {
                    X = gridLeft,
                    Width = measurement.ColumnOffset(pageColumns[titleColumns - 1] + 1 == bodyColumns[0] ? pageColumns.Count : titleColumns)
                };
            }
            if (titleRowIndexes.TryGetValue(anchor.From.Row + 1, out var titleRow))
            {
                var shift = gridTop + measurement.RowOffset(titleRow) + anchor.From.RowOffsetEmu / 9525d * scaleRatio - top;
                top += shift;
                bottom += shift;
                clipForControl = clipForControl with
                {
                    Y = gridTop,
                    Height = measurement.RowOffset(pageRows[titleRows - 1] + 1 == bodyRows[0] ? pageRows.Count : titleRows)
                };
            }
            if (!double.IsFinite(left) || !double.IsFinite(top) || !double.IsFinite(right) || !double.IsFinite(bottom) ||
                right <= left || bottom <= top || right <= clipForControl.Left || left >= clipForControl.Right ||
                bottom <= clipForControl.Top || top >= clipForControl.Bottom)
                continue;
            var items = new List<string>();
            var firstItemIndex = 1;
            if (item.Kind == FormControlKind.ListBox)
            {
                var count = FormControlListResolver.EstimateItemCount(item, sheet, workbook);
                var visible = Math.Max(1, (int)Math.Ceiling((bottom - top) / (FormControlRenderPlanner.ListItemRowHeight * scaleRatio)));
                var first = Math.Clamp((item.SelectedIndex ?? 1) - visible, 0, Math.Max(0, count - visible));
                firstItemIndex = first + 1;
                for (var index = first; index < count && index < first + visible; index++)
                    items.Add(FormControlListResolver.ResolveItemText(item, sheet, workbook, index + 1) ?? string.Empty);
            }
            result.Add(new PageFormControlBlock(new LayoutRect(left, top, right - left, bottom - top), item,
                FormControlListResolver.ResolveSelectedText(item, sheet, workbook), items)
            {
                BodyClip = clipForControl,
                Scale = scaleRatio,
                FirstItemIndex = firstItemIndex
            });
        }
        return result;
    }
}
