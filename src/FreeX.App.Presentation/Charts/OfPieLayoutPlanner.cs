using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>One plotted point of an of-pie series: its data point index, value and category label.</summary>
public readonly record struct OfPiePoint(int PointIndex, double Value, string Label);

/// <summary>
/// The geometry of a Pie of Pie / Bar of Pie chart in layout space: the main pie (including the
/// aggregate "Other" slice), the secondary pie slices or the secondary stacked-bar segments, and the
/// series lines joining the "Other" slice to the secondary plot.
/// </summary>
public sealed class OfPieGeometry
{
    /// <summary>Main pie slices (the aggregate "Other" slice last) followed by any secondary pie slices.</summary>
    public required IReadOnlyList<SeriesSlice> Slices { get; init; }

    /// <summary>The number of leading entries in <see cref="Slices"/> that belong to the main pie.</summary>
    public required int PrimarySliceCount { get; init; }

    /// <summary>Bar of Pie: the stacked secondary-bar segments, first secondary point on top. Empty for Pie of Pie.</summary>
    public required IReadOnlyList<SeriesBar> Bars { get; init; }

    /// <summary>The two series lines from the "Other" slice's edges to the secondary plot. Empty when not shown.</summary>
    public required IReadOnlyList<(LayoutPoint From, LayoutPoint To)> SeriesLines { get; init; }

    /// <summary>The data point index Excel gives the aggregate "Other" slice (one past the last point).</summary>
    public required int OtherPointIndex { get; init; }

    /// <summary>The share of the series total each point represents, keyed by point index (the "Other" slice included).</summary>
    public required IReadOnlyDictionary<int, double> Fractions { get; init; }
}

/// <summary>
/// Pure layout for Excel's Pie of Pie and Bar of Pie charts (<c>&lt;c:ofPieChart&gt;</c>). Excel
/// draws the main pie on the left with the aggregate "Other" slice centred at 3 o'clock, facing the
/// secondary plot on the right, which is <see cref="ChartModel.OfPieSecondPlotSize"/> percent of the
/// main pie and sits <see cref="ChartModel.OfPieGapWidth"/> percent of its own size away.
/// </summary>
public static class OfPieLayoutPlanner
{
    /// <summary>Excel's "auto" split moves the last three points to the secondary plot.</summary>
    public const int AutoSecondaryPointCount = 3;

    /// <summary>Category label Excel shows for the aggregate slice.</summary>
    public const string OtherLabel = "Other";

    /// <summary>The secondary bar's width as a fraction of its height.</summary>
    internal const double BarWidthToHeight = 1.0 / 3.0;

    /// <summary>
    /// The point indices Excel places in the secondary plot for the chart's split rule. Only
    /// positive values are plotted, so <paramref name="points"/> holds just those.
    /// </summary>
    public static IReadOnlySet<int> ResolveSecondaryPoints(ChartModel chart, IReadOnlyList<OfPiePoint> points)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(points);
        var result = new HashSet<int>();
        if (points.Count == 0)
            return result;

        switch (chart.OfPieSplitType)
        {
            case ChartOfPieSplitType.Value:
            {
                var threshold = chart.OfPieSplitPosition ?? 0;
                foreach (var point in points)
                {
                    if (point.Value < threshold)
                        result.Add(point.PointIndex);
                }

                break;
            }
            case ChartOfPieSplitType.Percent:
            {
                var total = points.Sum(point => point.Value);
                var threshold = chart.OfPieSplitPosition ?? 0;
                foreach (var point in points)
                {
                    if (total > 0 && point.Value / total * 100.0 < threshold)
                        result.Add(point.PointIndex);
                }

                break;
            }
            case ChartOfPieSplitType.Custom:
                foreach (var point in points)
                {
                    if (chart.OfPieCustomSplitPoints.Contains(point.PointIndex))
                        result.Add(point.PointIndex);
                }

                break;
            default:
            {
                // Position (and Auto, which Excel resolves to the last three points): the trailing
                // N points, leaving at least one in the main pie.
                var requested = chart.OfPieSplitType == ChartOfPieSplitType.Position && chart.OfPieSplitPosition is { } position
                    ? (int)Math.Round(position)
                    : AutoSecondaryPointCount;
                var count = Math.Clamp(requested, 0, Math.Max(0, points.Count - 1));
                for (var i = points.Count - count; i < points.Count; i++)
                    result.Add(points[i].PointIndex);
                break;
            }
        }

        return result;
    }

    /// <summary>
    /// Lays out the chart inside <paramref name="plot"/>. <paramref name="pointCount"/> is the
    /// series' full point count (blank and non-positive points included), which fixes the "Other"
    /// slice's point index the way Excel numbers it.
    /// </summary>
    public static OfPieGeometry Plan(ChartModel chart, IReadOnlyList<OfPiePoint> points, int pointCount, LayoutRect plot, int seriesIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(points);
        var isBar = chart.Type == ChartType.BarOfPie;
        var secondary = ResolveSecondaryPoints(chart, points);
        var primaryPoints = points.Where(point => !secondary.Contains(point.PointIndex)).ToList();
        var secondaryPoints = points.Where(point => secondary.Contains(point.PointIndex)).ToList();
        var otherIndex = Math.Max(pointCount, points.Count == 0 ? 0 : points.Max(point => point.PointIndex) + 1);

        var total = points.Sum(point => point.Value);
        var secondaryTotal = secondaryPoints.Sum(point => point.Value);
        var fractions = new Dictionary<int, double>();
        foreach (var point in points)
            fractions[point.PointIndex] = total > 0 ? point.Value / total : 0;
        if (secondaryPoints.Count > 0)
            fractions[otherIndex] = total > 0 ? secondaryTotal / total : 0;

        // Size both plots so the pair fits the plot rectangle side by side.
        var secondScale = Math.Clamp(chart.OfPieSecondPlotSize, 5, 200) / 100.0;
        var gapScale = Math.Clamp(chart.OfPieGapWidth, 0, 500) / 100.0;
        var secondaryWidthUnits = isBar ? 2 * secondScale * BarWidthToHeight : 2 * secondScale;
        var widthUnits = 2 + (gapScale * secondScale) + secondaryWidthUnits;
        var heightUnits = 2 * Math.Max(1, secondScale);
        var radius = Math.Max(0, Math.Min(plot.Width / widthUnits, plot.Height / heightUnits));
        var secondRadius = radius * secondScale;
        var centerY = plot.Y + (plot.Height / 2);
        var left = plot.X + ((plot.Width - (widthUnits * radius)) / 2);
        var primaryCenter = new LayoutPoint(left + radius, centerY);
        var secondaryLeft = left + (2 * radius) + (gapScale * secondRadius);

        var slices = new List<SeriesSlice>(points.Count + 1);

        // Main pie: the "Other" slice is centred at 3 o'clock and drawn last, so the first point
        // starts where it ends and the slices run clockwise round to it.
        var otherSweep = total > 0 ? secondaryTotal / total * 360.0 : 0;
        var angle = 90.0 + (otherSweep / 2);
        foreach (var point in primaryPoints)
        {
            var sweep = total > 0 ? point.Value / total * 360.0 : 0;
            slices.Add(BuildSlice(chart, seriesIndex, point.PointIndex, point.Value, fractions[point.PointIndex], point.Label, primaryCenter, radius, angle, sweep));
            angle += sweep;
        }

        LayoutArc? otherArc = null;
        if (secondaryPoints.Count > 0)
        {
            var other = BuildSlice(chart, seriesIndex, otherIndex, secondaryTotal, fractions[otherIndex], OtherLabel, primaryCenter, radius, 90.0 - (otherSweep / 2), otherSweep);
            otherArc = other.Arc;
            slices.Add(other);
        }

        var primarySliceCount = slices.Count;
        var bars = new List<SeriesBar>();
        var lines = new List<(LayoutPoint, LayoutPoint)>();
        if (secondaryPoints.Count > 0 && secondaryTotal > 0)
        {
            LayoutPoint secondaryTop;
            LayoutPoint secondaryBottom;
            if (isBar)
            {
                var barHeight = 2 * secondRadius;
                var barWidth = barHeight * BarWidthToHeight;
                var top = centerY - secondRadius;
                foreach (var point in secondaryPoints)
                {
                    var height = point.Value / secondaryTotal * barHeight;
                    bars.Add(new SeriesBar(point.PointIndex, point.Value, new LayoutRect(secondaryLeft, top, barWidth, height)));
                    top += height;
                }

                secondaryTop = new LayoutPoint(secondaryLeft, centerY - secondRadius);
                secondaryBottom = new LayoutPoint(secondaryLeft, centerY + secondRadius);
            }
            else
            {
                // Secondary pie: the first secondary point faces the main pie (centred at 9 o'clock)
                // and the rest follow clockwise.
                var secondaryCenter = new LayoutPoint(secondaryLeft + secondRadius, centerY);
                var firstSweep = secondaryPoints[0].Value / secondaryTotal * 360.0;
                var secondaryAngle = 270.0 - (firstSweep / 2);
                foreach (var point in secondaryPoints)
                {
                    var sweep = point.Value / secondaryTotal * 360.0;
                    slices.Add(new SeriesSlice(
                        point.PointIndex,
                        point.Value,
                        fractions[point.PointIndex],
                        point.Label,
                        new LayoutArc(secondaryCenter, secondRadius, 0, secondaryAngle, sweep)));
                    secondaryAngle += sweep;
                }

                secondaryTop = new LayoutPoint(secondaryCenter.X, centerY - secondRadius);
                secondaryBottom = new LayoutPoint(secondaryCenter.X, centerY + secondRadius);
            }

            if (chart.ShowSeriesLines && otherArc is { } arc)
            {
                lines.Add((PolarToPixel(arc.Center, arc.StartAngleDegrees, arc.OuterRadius), secondaryTop));
                lines.Add((PolarToPixel(arc.Center, arc.EndAngleDegrees, arc.OuterRadius), secondaryBottom));
            }
        }

        return new OfPieGeometry
        {
            Slices = slices,
            PrimarySliceCount = primarySliceCount,
            Bars = bars,
            SeriesLines = lines,
            OtherPointIndex = otherIndex,
            Fractions = fractions,
        };
    }

    private static SeriesSlice BuildSlice(
        ChartModel chart,
        int seriesIndex,
        int pointIndex,
        double value,
        double fraction,
        string label,
        LayoutPoint center,
        double radius,
        double startAngle,
        double sweep)
    {
        var sliceCenter = center;
        if (chart.ExplodedSliceDistance > 0 && ChartRenderPolicyPlanner.IsPieSliceExploded(chart, seriesIndex, pointIndex))
            sliceCenter = PolarToPixel(center, startAngle + (sweep / 2), radius * chart.ExplodedSliceDistance);

        return new SeriesSlice(pointIndex, value, fraction, label, new LayoutArc(sliceCenter, radius, 0, startAngle, sweep));
    }

    /// <summary>A point on a circle, the angle measured clockwise from 12 o'clock (screen Y grows downward).</summary>
    public static LayoutPoint PolarToPixel(LayoutPoint center, double angleDegrees, double radius) =>
        ChartLayoutEngine.PolarToPixel(center, angleDegrees, radius);
}
