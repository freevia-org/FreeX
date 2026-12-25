using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

/// <summary>Maps contiguous visible grid sections to their positions on the worksheet.</summary>
internal static class WorksheetBackgroundLayoutPlanner
{
    internal sealed record Section(int Start, int Count, double Offset);

    internal static IReadOnlyList<Section> Rows(Sheet sheet, IReadOnlyList<RowMetric> metrics) =>
        Sections(metrics.Select(m => (m.Row, Math.Max(2, m.Height))).ToArray(),
            row => RowOffset(sheet, row));

    internal static IReadOnlyList<Section> Columns(Sheet sheet, IReadOnlyList<ColMetric> metrics, double columnScale = 1) =>
        Sections(metrics.Select(m => (m.Col, Math.Max(2, m.Width))).ToArray(),
            col => ColumnOffset(sheet, col) * columnScale);

    private static IReadOnlyList<Section> Sections((uint Index, double Size)[] metrics, Func<uint, double> offset)
    {
        if (metrics.Length == 0) return [];
        var result = new List<Section>();
        var start = 0;
        var origin = offset(metrics[0].Index);
        var end = origin + metrics[0].Size;
        for (var i = 1; i < metrics.Length; i++)
        {
            if (metrics[i].Index != metrics[i - 1].Index + 1)
            {
                var next = offset(metrics[i].Index);
                if (Math.Abs(next - end) > 0.001)
                {
                    result.Add(new(start, i - start, origin));
                    start = i;
                    origin = next;
                    end = next;
                }
            }
            end += metrics[i].Size;
        }
        result.Add(new(start, metrics.Length - start, origin));
        return result;
    }

    private static double RowOffset(Sheet sheet, uint row)
    {
        var count = row - 1;
        var defaultSize = Math.Max(2, sheet.DefaultRowHeight);
        var offset = count * defaultSize;
        foreach (var (index, size) in sheet.RowHeights)
            if (index < row) offset += Math.Max(2, size) - defaultSize;
        foreach (var index in sheet.HiddenRows.Concat(sheet.FilterHiddenRows).Concat(sheet.GroupHiddenRows).Distinct())
            if (index < row) offset -= Math.Max(2, sheet.RowHeights.GetValueOrDefault(index, sheet.DefaultRowHeight));
        return offset;
    }

    private static double ColumnOffset(Sheet sheet, uint column)
    {
        static double Width(double value) => Math.Max(2, Math.Max(1, ColumnWidthPixelMapper.ColumnWidthToPixels(value)));
        var defaultSize = Width(sheet.DefaultColumnWidth);
        var offset = (column - 1) * defaultSize;
        foreach (var (index, size) in sheet.ColumnWidths)
            if (index < column) offset += Width(size) - defaultSize;
        foreach (var index in sheet.HiddenCols.Concat(sheet.GroupHiddenCols).Distinct())
            if (index < column) offset -= Width(sheet.ColumnWidths.GetValueOrDefault(index, sheet.DefaultColumnWidth));
        return offset;
    }

    // Avalonia's tiled ImageBrush shifts its source by the destination origin.
    internal static double TileOrigin(double offset, double tileSize) =>
        tileSize > 0 && double.IsFinite(tileSize) && double.IsFinite(offset) ? offset % tileSize : 0;
}
