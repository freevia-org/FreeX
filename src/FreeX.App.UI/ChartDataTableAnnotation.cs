using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Series;

namespace FreeX.App.UI;

/// <summary>
/// Excel's series-by-category chart data table, drawn in screen space under the plot area: the
/// series names (with their legend keys) sit in a column left of the plot, and the category
/// columns divide the plot width into its category slots, so each value sits under its category
/// and the header row takes the place of the category axis labels. Geometry comes from the shared
/// <see cref="ChartDataTableLayoutPlanner"/>, as in the macOS/Linux renderer and the PDF export.
/// </summary>
internal sealed class ChartDataTableAnnotation : Annotation
{
    public required IReadOnlyList<IReadOnlyList<string>> Rows { get; init; }

    /// <summary>Table row → chart series index, for rows that show a legend key.</summary>
    public required IReadOnlyDictionary<int, int> LegendKeys { get; init; }

    /// <summary>Height of one table row, in plot pixels.</summary>
    public required double RowHeight { get; init; }

    /// <summary>Space between the plot area's bottom edge and the table (the bottom axis labels).</summary>
    public double TopOffset { get; init; }

    public OxyColor Fill { get; init; } = OxyColors.White;
    public OxyColor Stroke { get; init; } = OxyColor.FromRgb(166, 166, 166);
    public double StrokeThickness { get; init; } = 1;
    public bool ShowOutline { get; init; } = true;
    public bool ShowHorizontalBorder { get; init; } = true;
    public bool ShowVerticalBorder { get; init; } = true;

    /// <summary>The category axis title, drawn under the table (Excel moves it below the table).</summary>
    public string? AxisTitle { get; init; }
    public string? AxisTitleFont { get; init; }
    public double AxisTitleFontSize { get; init; } = 10;
    public double AxisTitleFontWeight { get; init; } = FontWeights.Normal;
    public OxyColor AxisTitleColor { get; init; } = OxyColors.Black;

    public double TableHeight => Rows.Count * RowHeight;

    public ChartDataTableAnnotation()
    {
        Layer = AnnotationLayer.AboveSeries;
        FontSize = 9;
        TextColor = OxyColor.FromRgb(64, 64, 64);
        ClipByXAxis = false;
        ClipByYAxis = false;
    }

    /// <summary>The table sits outside the plot area, so clip to the whole chart, not the axes.</summary>
    public override OxyRect GetClippingRect() =>
        PlotModel is null ? base.GetClippingRect() : new OxyRect(0, 0, PlotModel.Width, PlotModel.Height);

    /// <summary>The planned table geometry for the current plot area.</summary>
    public ChartDataTableLayoutPlanner.SeriesRowLayout Plan(IRenderContext rc)
    {
        var plot = PlotModel.PlotArea;
        return ChartDataTableLayoutPlanner.PlanSeriesRowColumns(
            Rows, LegendKeys, plot.Left, plot.Width, FontSize, new RenderContextTextMeasurer(rc, ResolveFont()), ResolveFont());
    }

    public override void Render(IRenderContext rc)
    {
        if (Rows.Count == 0 || PlotModel is null)
            return;

        var grid = Plan(rc);
        var font = ResolveFont();
        var left = grid.Left;
        var width = grid.Widths.Sum();
        var top = PlotModel.PlotArea.Bottom + TopOffset;
        var height = TableHeight;
        var right = left + width;
        var bottom = top + height;
        // The top-left cell (above the series names) stays empty and unframed, as in Excel: the
        // header row starts at the plot area's left edge.
        var headerLeft = left + grid.Widths[0];
        var edge = EdgeRenderingMode.PreferSharpness;

        rc.DrawRectangle(new OxyRect(headerLeft, top, right - headerLeft, RowHeight), Fill, OxyColors.Undefined, 0, edge);
        rc.DrawRectangle(new OxyRect(left, top + RowHeight, width, Math.Max(0, height - RowHeight)), Fill, OxyColors.Undefined, 0, edge);

        var stroke = StrokeThickness > 0 ? Stroke : OxyColors.Undefined;
        if (ShowOutline && StrokeThickness > 0)
        {
            Line(rc, headerLeft, top, right, top);
            Line(rc, left, bottom, right, bottom);
            Line(rc, right, top, right, bottom);
            Line(rc, left, top + RowHeight, left, bottom);
            Line(rc, left, top + RowHeight, headerLeft, top + RowHeight);
            Line(rc, headerLeft, top, headerLeft, top + RowHeight);
        }

        if (ShowVerticalBorder && StrokeThickness > 0)
        {
            var x = left;
            for (var column = 0; column < grid.Widths.Count - 1; column++)
            {
                x += grid.Widths[column];
                Line(rc, x, column == 0 ? top + RowHeight : top, x, bottom);
            }
        }

        for (var row = 0; row < Rows.Count; row++)
        {
            var rowTop = top + row * RowHeight;
            if (ShowHorizontalBorder && StrokeThickness > 0 && row > 0)
                Line(rc, left, rowTop, right, rowTop);

            var x = left;
            for (var column = 0; column < grid.Widths.Count; column++)
            {
                var cellWidth = grid.Widths[column];
                var text = column < Rows[row].Count ? Rows[row][column] : string.Empty;
                var hasKey = ChartDataTableLegendKeyPlanner.TryGetKey(true, LegendKeys, row, column, out var seriesIndex);
                var keyWidth = hasKey ? Math.Min(12, Math.Max(0, cellWidth - 8)) : 0;
                if (hasKey)
                {
                    text = ChartDataTableLegendKeyPlanner.GetLabel(text, true);
                    var keySize = Math.Min(8, Math.Min(keyWidth, RowHeight));
                    if (keySize > 0)
                        DrawLegendKey(rc, seriesIndex, row - 1, new OxyRect(x + 4, rowTop + (RowHeight - keySize) / 2, keySize, keySize));
                }

                var textWidth = Math.Max(0, cellWidth - keyWidth - 8);
                if (textWidth > 0 && !string.IsNullOrEmpty(text))
                {
                    var centered = column > 0;
                    rc.DrawText(
                        new ScreenPoint(centered ? x + keyWidth + 4 + textWidth / 2 : x + keyWidth + 4, rowTop + RowHeight / 2),
                        text,
                        TextColor,
                        font,
                        grid.FontSize,
                        FontWeights.Normal,
                        0,
                        centered ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                        VerticalAlignment.Middle,
                        new OxySize(textWidth, RowHeight));
                }

                x += cellWidth;
            }
        }

        if (!string.IsNullOrWhiteSpace(AxisTitle))
        {
            var plot = PlotModel.PlotArea;
            rc.DrawText(
                new ScreenPoint(plot.Left + plot.Width / 2, bottom + 4),
                AxisTitle,
                AxisTitleColor,
                AxisTitleFont ?? font,
                AxisTitleFontSize,
                AxisTitleFontWeight,
                0,
                HorizontalAlignment.Center,
                VerticalAlignment.Top);
        }

        void Line(IRenderContext context, double x1, double y1, double x2, double y2) =>
            context.DrawLine([new ScreenPoint(x1, y1), new ScreenPoint(x2, y2)], stroke, StrokeThickness, edge);
    }

    private string? ResolveFont() => Font ?? PlotModel?.DefaultFont;

    private void DrawLegendKey(IRenderContext rc, int seriesIndex, int ordinal, OxyRect box)
    {
        var plotted = PlotModel.Series.Where(series => series.IsVisible).ToList();
        var series = plotted.FirstOrDefault(item => item.Tag is int tag && tag == seriesIndex) ??
                     (ordinal >= 0 && ordinal < plotted.Count ? plotted[ordinal] : null);
        switch (series)
        {
            case LineSeries line when line is not AreaSeries:
                // A line series' key is a short stroke in its color through the middle of the box.
                var middle = box.Top + box.Height / 2;
                rc.DrawLine(
                    [new ScreenPoint(box.Left - 2, middle), new ScreenPoint(box.Right + 2, middle)],
                    line.ActualColor, Math.Max(1, Math.Min(2, line.StrokeThickness)), EdgeRenderingMode.Automatic);
                if (line.MarkerType != MarkerType.None)
                    rc.DrawRectangle(new OxyRect(box.Left + box.Width / 4, box.Top + box.Height / 4, box.Width / 2, box.Height / 2),
                        line.ActualMarkerFill, OxyColors.Undefined, 0, EdgeRenderingMode.Automatic);
                break;
            default:
                rc.DrawRectangle(box, ResolveSeriesFill(series), OxyColors.Undefined, 0, EdgeRenderingMode.PreferSharpness);
                break;
        }
    }

    private static OxyColor ResolveSeriesFill(Series? series) => series switch
    {
        BarSeries bar => bar.ActualFillColor,
        RectangleBarSeries rectangles => rectangles.ActualFillColor,
        AreaSeries area => area.ActualFill,
        LineSeries line => line.ActualColor,
        _ => OxyColors.Gray
    };

    /// <summary>Measures table text with the render context OxyPlot draws it with.</summary>
    private sealed class RenderContextTextMeasurer(IRenderContext rc, string? defaultFont) : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic)
        {
            if (string.IsNullOrEmpty(text))
                return TextSize.Empty;
            var size = rc.MeasureText(text, fontFamily ?? defaultFont, fontSize, bold ? FontWeights.Bold : FontWeights.Normal);
            return new TextSize(size.Width, size.Height);
        }
    }
}
