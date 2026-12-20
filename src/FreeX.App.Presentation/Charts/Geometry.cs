using Free.Shared.Drawing;
using FreeX.Core.Model;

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
    public const double DefaultRotationX = 30;

    public static (LayoutPoint Center, double Radius, double Depth, double VerticalScale) Fit(
        LayoutRect plot, Chart3DViewModel? view = null)
    {
        // A horizontal disc viewed at the authored elevation projects to an ellipse.
        var elevation = Math.Clamp(view?.RotationX ?? DefaultRotationX, -90, 90);
        var verticalScale = Math.Abs(Math.Sin(elevation * Math.PI / 180));
        const double depthRatio = 0.22;
        var radius = Math.Max(0, Math.Min(plot.Width / 2, plot.Height / (2 * verticalScale + depthRatio)));
        var depth = radius * depthRatio;
        return (new LayoutPoint(plot.Center.X, plot.Center.Y - depth / 2), radius, depth, verticalScale);
    }
}

/// <summary>Depth direction relative to the default 3-D chart view.</summary>
public static class ThreeDDepthProjection
{
    public static LayoutPoint ResolveFactors(Chart3DViewModel? view)
    {
        var scale = Math.Clamp(view?.DepthPercent ?? 100, 20, 2000) / 100.0;
        var x = Math.Clamp(view?.RotationX ?? 15, -90, 90) * Math.PI / 180;
        var y = (view?.RotationY ?? 20) * Math.PI / 180;
        var defaultX = 15 * Math.PI / 180;
        var defaultY = 20 * Math.PI / 180;
        var across = Math.Sin(y) / Math.Sin(defaultY);
        var vertical = Math.Sin(x) * Math.Cos(y) / (Math.Sin(defaultX) * Math.Cos(defaultY));
        if (Math.Abs(across) < 1e-12) across = 0;
        if (Math.Abs(vertical) < 1e-12) vertical = 0;
        return new LayoutPoint(scale * across, scale * vertical);
    }
}

/// <summary>Visible top and end faces of an extruded area, split at missing values.</summary>
public static class ThreeDAreaProjection
{
    public static LayoutPoint DepthOffset(LayoutRect plot, Chart3DViewModel? view = null)
    {
        var depth = Math.Clamp(Math.Min(plot.Width, plot.Height) * 0.045, 0, 12);
        var factors = ThreeDDepthProjection.ResolveFactors(view);
        return new LayoutPoint(depth * factors.X, -depth * 0.65 * factors.Y);
    }

    public static IEnumerable<(bool EndFace, IReadOnlyList<LayoutPoint> Points)> Faces(SeriesLayout series)
    {
        var offset = series.AreaDepthOffset;
        if (offset.X == 0 && offset.Y == 0)
            yield break;

        LayoutPoint Back(LayoutPoint p) => new(p.X + offset.X, p.Y + offset.Y);
        bool Finite(int index)
        {
            var p = series.Points[index].Position;
            return double.IsFinite(p.X) && double.IsFinite(p.Y);
        }

        var start = 0;
        while (start < series.Points.Count)
        {
            while (start < series.Points.Count && !Finite(start))
                start++;
            var end = start;
            while (end < series.Points.Count && Finite(end))
                end++;
            if (end - start >= 2)
            {
                var top = new List<LayoutPoint>();
                for (var i = start; i < end; i++)
                    top.Add(series.Points[i].Position);
                for (var i = end - 1; i >= start; i--)
                    top.Add(Back(series.Points[i].Position));
                yield return (false, top);
                var last = series.Points[offset.X < 0 ? start : end - 1].Position;
                var baseline = new LayoutPoint(last.X, series.AreaBaseline);
                yield return (true, new[] { last, baseline, Back(baseline), Back(last) });
            }
            start = end + 1;
        }
    }
}

/// <summary>Projects line segments into ribbons, preserving gaps in the source line.</summary>
public static class ThreeDLineProjection
{
    public static IEnumerable<IReadOnlyList<LayoutPoint>> Ribbons(SeriesLayout series)
    {
        var offset = series.LineDepthOffset;
        if (offset.X == 0 && offset.Y == 0)
            yield break;

        var points = series.CurvePoints.Count > 1
            ? series.CurvePoints
            : series.Points.Select(point => point.Position).ToArray();
        var run = new List<LayoutPoint>();
        IReadOnlyList<LayoutPoint> Ribbon()
        {
            var polygon = new List<LayoutPoint>(run.Count * 2);
            polygon.AddRange(run);
            for (var i = run.Count - 1; i >= 0; i--)
                polygon.Add(new LayoutPoint(run[i].X + offset.X, run[i].Y + offset.Y));
            return polygon;
        }

        foreach (var point in points)
        {
            if (double.IsFinite(point.X) && double.IsFinite(point.Y))
            {
                run.Add(point);
                continue;
            }
            if (run.Count >= 2)
                yield return Ribbon();
            run.Clear();
        }
        if (run.Count >= 2)
            yield return Ribbon();
    }
}
