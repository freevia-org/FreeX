using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

internal sealed record PageBreakPreviewPane(
    ViewportModel Viewport, double Left, double Top, double Width, double Height)
{
    public bool Contains(double x, double y) =>
        x >= Left && x < Left + Width && y >= Top && y < Top + Height;
}

internal static class PageBreakPreviewSplitPaneProjection
{
    // Coordinates are relative to the worksheet body. Each pane has its own scroll position.
    public static IReadOnlyList<PageBreakPreviewPane> Create(
        ViewportModel viewport, double zoom, double minimumColumnWidth, double minimumRowHeight,
        double width, double height)
    {
        if (viewport.SplitPanes is not { } split)
            return [];

        var topRows = split.TopRows ?? [];
        var leftColumns = split.LeftColumns ?? [];
        var topHeight = Math.Min(height, topRows.Sum(row => Math.Max(minimumRowHeight, row.Height) * zoom));
        var leftWidth = Math.Min(width, leftColumns.Sum(col => Math.Max(minimumColumnWidth, col.Width) * zoom));
        var panes = new List<PageBreakPreviewPane>(4);

        void Add(IReadOnlyList<RowMetric> rows, IReadOnlyList<ColMetric> columns,
            double left, double top, double paneWidth, double paneHeight)
        {
            if (rows.Count == 0 || columns.Count == 0 || paneWidth <= 0 || paneHeight <= 0)
                return;
            var local = viewport with { RowMetrics = rows, ColMetrics = columns, SplitPanes = null };
            local = PageBreakPreviewInstructionBuilder.ProjectToDisplaySpace(
                local, zoom, minimumColumnWidth, minimumRowHeight);
            panes.Add(new PageBreakPreviewPane(local, left, top, paneWidth, paneHeight));
        }

        Add(topRows, leftColumns, 0, 0, leftWidth, topHeight);
        Add(topRows, split.TopRightColumns ?? viewport.ColMetrics,
            leftWidth, 0, width - leftWidth, topHeight);
        Add(split.BottomLeftRows ?? viewport.RowMetrics, leftColumns,
            0, topHeight, leftWidth, height - topHeight);
        Add(viewport.RowMetrics, viewport.ColMetrics,
            leftWidth, topHeight, width - leftWidth, height - topHeight);
        return panes;
    }
}
