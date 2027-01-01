using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

public static class ChartAxisLabelPlacement
{
    public static AxisSide ResolveSide(AxisSide axisSide, ChartAxisTickLabelPosition position) =>
        position switch
        {
            ChartAxisTickLabelPosition.Low => axisSide is AxisSide.Bottom or AxisSide.Top ? AxisSide.Bottom : AxisSide.Left,
            ChartAxisTickLabelPosition.High => axisSide is AxisSide.Bottom or AxisSide.Top ? AxisSide.Top : AxisSide.Right,
            _ => axisSide
        };

    // OOXML stores the category-label offset as a percentage of the default spacing.
    public static double CategoryGap(double fontSize, int offset) =>
        Math.Max(0, fontSize) * 0.5 * Math.Clamp(offset, 0, 1000) / 100;

    public static double AlignmentFraction(ChartAxisLabelAlignment alignment) => alignment switch
    {
        ChartAxisLabelAlignment.Left => 0,
        ChartAxisLabelAlignment.Right => 1,
        _ => 0.5
    };

    // Category slots extend halfway to neighboring ticks, ending at the axis bounds.
    public static (double Start, double End) CategoryBounds(IReadOnlyList<AxisTick> ticks, int first, int last, AxisScale scale)
    {
        var low = Math.Min(scale.ScreenMin, scale.ScreenMax);
        var high = Math.Max(scale.ScreenMin, scale.ScreenMax);
        var a = ticks[first].Position;
        var b = ticks[last].Position;
        var before = first > 0 ? (ticks[first - 1].Position + a) / 2 :
            (scale.ScreenMin <= scale.ScreenMax ? low : high);
        var after = last + 1 < ticks.Count ? (b + ticks[last + 1].Position) / 2 :
            (scale.ScreenMin <= scale.ScreenMax ? high : low);
        return (Math.Min(before, after), Math.Max(before, after));
    }

    public static double CategoryAnchor(double center, double start, double end, ChartAxisLabelAlignment alignment) =>
        alignment switch
        {
            ChartAxisLabelAlignment.Left => start,
            ChartAxisLabelAlignment.Right => end,
            _ => center
        };

    public static double AlignedLeft(double anchor, double width, ChartAxisLabelAlignment alignment) =>
        anchor - width * AlignmentFraction(alignment);

    public static bool LineSuppressed(ChartModel chart, bool horizontal, bool secondary = false) =>
        secondary ? chart.SecondaryAxisLineSuppressed ?? chart.YAxisLineSuppressed
            : horizontal ? chart.XAxisLineSuppressed : chart.YAxisLineSuppressed;

    public static CellColor? LineColor(ChartModel chart, bool horizontal, bool secondary = false) =>
        secondary ? chart.SecondaryAxisLineColor ?? chart.YAxisLineColor :
        horizontal ? chart.XAxisLineColor : chart.YAxisLineColor;

    public static double LineThickness(ChartModel chart, bool horizontal, bool secondary = false) =>
        secondary ? chart.SecondaryAxisLineThickness ?? chart.YAxisLineThickness :
        horizontal ? chart.XAxisLineThickness : chart.YAxisLineThickness;

    public static bool ShowLabels(ChartModel chart, bool horizontal, bool secondary = false) =>
        secondary ? chart.SecondaryAxisShowLabels ?? chart.ShowYAxisLabels :
        horizontal ? chart.ShowXAxisLabels : chart.ShowYAxisLabels;

    public static ChartAxisTickLabelPosition GetPosition(ChartModel chart, AxisSide side, bool secondary = false) =>
        secondary ? chart.SecondaryAxisTickLabelPosition ?? chart.YAxisTickLabelPosition :
        side is AxisSide.Bottom or AxisSide.Top ? chart.XAxisTickLabelPosition : chart.YAxisTickLabelPosition;
}
