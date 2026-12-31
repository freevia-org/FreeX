using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public sealed record NoteTableCellBox(TableCell Cell, int Row, int RowSpan, double X, double Y, double Width, double Height, double ContentHeight);
public sealed record NoteTableLayout(double Width, double Height, IReadOnlyList<NoteTableCellBox> Cells);
public readonly record struct NoteTableCellPadding(double Left, double Top, double Right, double Bottom);

/// <summary>Projects note tables into the same logical grid used by body tables.</summary>
public static class NoteTableLayoutPlanner
{
    public static NoteTableCellPadding ResolvePadding(Table table, TableCell cell)
    {
        var margins = cell.Margins ?? table.DefaultCellMargins ?? TableCellMargins.Default;
        const double dipPerPoint = 96d / 72;
        // Match the WPF table inset while retaining tighter authored margins.
        return new(Math.Clamp(margins.LeftPt * dipPerPoint, 0, 4),
            Math.Max(0, margins.TopPt * dipPerPoint),
            Math.Clamp(margins.RightPt * dipPerPoint, 0, 4),
            Math.Max(0, margins.BottomPt * dipPerPoint));
    }

    public static double ResolveContentOffset(Table table, NoteTableCellBox box)
    {
        var padding = ResolvePadding(table, box.Cell);
        return TableCellVerticalLayoutPlanner.ResolveContentOffset(box.Cell.VerticalAlignment, box.Height,
            box.ContentHeight, (padding.Top + padding.Bottom) / 2);
    }

    public static NoteTableLayout Build(Table table, double availableWidth, Func<TableCell, double, double> measureCell)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(measureCell);
        var count = TableColumnLayoutPlanner.ResolveGridColumnCount(table);
        if (count == 0 || availableWidth <= 0) return new(0, 0, []);
        var preferred = TableColumnLayoutPlanner.ResolveTableWidthDip(table);
        var width = preferred > 0 ? Math.Min(availableWidth, preferred) : availableWidth;
        var columns = TableColumnLayoutPlanner.AllocateColumnWidths(table, count, width);
        var edges = new double[count + 1];
        for (var i = 0; i < count; i++) edges[i + 1] = edges[i] + columns[i];
        var rows = new double[table.Rows.Count];
        var pending = new List<(TableCell Cell, int Row, int Span, double X, double Width, double Height, double ContentHeight)>();
        for (var row = 0; row < table.Rows.Count; row++)
        {
            if (table.Rows[row].HeightPt is > 0 and var heightPt)
                rows[row] = PageLayout.PointsToDip(heightPt);
            foreach (var cell in TableGridProjection.ProjectRow(table.Rows[row]))
            {
                if (cell.StartColumn >= count || cell.Cell.VerticalMerge == VerticalMergeState.Continue) continue;
                var end = Math.Min(count, cell.EndColumnExclusive);
                var cellWidth = edges[end] - edges[cell.StartColumn];
                var x = table.RightToLeft ? edges[count] - edges[end] : edges[cell.StartColumn];
                var span = 1;
                if (cell.Cell.VerticalMerge == VerticalMergeState.Restart)
                    while (row + span < table.Rows.Count &&
                        TableGridProjection.At(table.Rows[row + span], cell.StartColumn)?.Cell.VerticalMerge == VerticalMergeState.Continue)
                        span++;
                var padding = ResolvePadding(table, cell.Cell);
                var contentHeight = Math.Max(0, measureCell(cell.Cell, Math.Max(1, cellWidth - padding.Left - padding.Right)));
                var measured = contentHeight + padding.Top + padding.Bottom;
                pending.Add((cell.Cell, row, span, x, cellWidth, measured, contentHeight));
                if (span == 1) rows[row] = Math.Max(rows[row], measured);
            }
        }
        foreach (var cell in pending.Where(cell => cell.Span > 1))
        {
            var current = rows.Skip(cell.Row).Take(cell.Span).Sum();
            if (cell.Height > current) rows[cell.Row + cell.Span - 1] += cell.Height - current;
        }
        var y = new double[rows.Length + 1];
        for (var i = 0; i < rows.Length; i++) y[i + 1] = y[i] + rows[i];
        return new(edges[count], y[^1], pending.Select(cell => new NoteTableCellBox(cell.Cell, cell.Row, cell.Span,
            cell.X, y[cell.Row], cell.Width, y[cell.Row + cell.Span] - y[cell.Row], cell.ContentHeight)).ToArray());
    }
}
