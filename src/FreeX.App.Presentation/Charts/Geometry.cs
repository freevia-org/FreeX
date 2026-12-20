using Free.Shared.Drawing;

namespace FreeX.App.Presentation.Charts;

/// <summary>
/// The plot rectangle the chart body is laid out inside, in pixel space. This is the input region
/// the layout engine maps data into after title, legend, and axis gutters have been reserved.
/// </summary>
public readonly record struct PlotRect(double X, double Y, double Width, double Height)
{
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;

    public LayoutRect ToRect() => new(X, Y, Width, Height);
}

/// <summary>
/// A pie/doughnut slice arc, described the way the desktop hosts draw pie wedges: a center, an
/// outer radius, an optional inner radius, and a start/sweep angle in degrees.
/// </summary>
public readonly record struct LayoutArc(
    LayoutPoint Center,
    double OuterRadius,
    double InnerRadius,
    double StartAngleDegrees,
    double SweepAngleDegrees)
{
    /// <summary>Vertical projection of the circular face.</summary>
    public double VerticalScale { get; init; } = 1;

    /// <summary>Visible extrusion below the face, in layout pixels.</summary>
    public double Depth { get; init; }

    public LayoutPoint Project(double angleDegrees, double radius)
    {
        var radians = angleDegrees * Math.PI / 180;
        return new LayoutPoint(Center.X + radius * Math.Sin(radians),
            Center.Y - radius * Math.Cos(radians) * VerticalScale);
    }

    /// <summary>Angular intervals on the front half of this slice.</summary>
    public IEnumerable<(double Start, double End)> FrontEdges()
    {
        if (Depth <= 0 || SweepAngleDegrees <= 0)
            yield break;
        var start = ((StartAngleDegrees % 360) + 360) % 360;
        var end = start + Math.Min(360, SweepAngleDegrees);
        for (var turn = 0; turn <= 1; turn++)
        {
            var a = Math.Max(start, 90 + 360 * turn);
            var b = Math.Min(end, 270 + 360 * turn);
            if (b > a)
                yield return (a, b);
        }
    }

    public double EndAngleDegrees => StartAngleDegrees + SweepAngleDegrees;

    /// <summary>The mid-angle of the slice, useful for label placement and exploded offsets.</summary>
    public double MidAngleDegrees => StartAngleDegrees + (SweepAngleDegrees / 2);
}

/// <summary>Projection shared by the 3-D pie face, labels and hit testing.</summary>
public static class ThreeDPieProjection
{
    public const double VerticalScale = 0.65;

    public static (LayoutPoint Center, double Radius, double Depth) Fit(LayoutRect plot)
    {
        var radius = Math.Max(0, Math.Min(plot.Width / 2, plot.Height / (2 * VerticalScale + 0.22)));
        var depth = radius * 0.22;
        return (new LayoutPoint(plot.Center.X, plot.Center.Y - depth / 2), radius, depth);
    }
}
