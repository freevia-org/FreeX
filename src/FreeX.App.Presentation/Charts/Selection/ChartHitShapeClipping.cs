using Free.Shared.Drawing;

namespace FreeX.App.Presentation.Charts.Selection;

/// <summary>Clips data geometry before computing selection and highlight bounds.</summary>
internal static class ChartHitShapeClipping
{
    public static ChartHitShape? Clip(ChartHitShape shape, LayoutRect clip)
    {
        switch (shape)
        {
            case SegmentsHitShape segments:
                var visibleSegments = new List<(LayoutPoint, LayoutPoint)>();
                foreach (var (from, to) in segments.Segments)
                    if (ClipSegment(from, to, clip) is { } segment)
                        visibleSegments.Add(segment);
                return visibleSegments.Count == 0 ? null : new SegmentsHitShape(visibleSegments, segments.Tolerance);
            case PolygonHitShape polygon:
                var points = polygon.Points.ToList();
                points = ClipEdge(points, p => p.X >= clip.Left, (a, b) => AtX(a, b, clip.Left));
                points = ClipEdge(points, p => p.X <= clip.Right, (a, b) => AtX(a, b, clip.Right));
                points = ClipEdge(points, p => p.Y >= clip.Top, (a, b) => AtY(a, b, clip.Top));
                points = ClipEdge(points, p => p.Y <= clip.Bottom, (a, b) => AtY(a, b, clip.Bottom));
                return points.Count < 3 ? null : new PolygonHitShape(points);
            case CirclesHitShape circles:
                var visibleCircles = circles.Circles.Where(c =>
                {
                    var x = Math.Clamp(c.Center.X, clip.Left, clip.Right);
                    var y = Math.Clamp(c.Center.Y, clip.Top, clip.Bottom);
                    return Math.Pow(c.Center.X - x, 2) + Math.Pow(c.Center.Y - y, 2) <= c.Radius * c.Radius;
                }).ToArray();
                return visibleCircles.Length == 0 ? null : new CirclesHitShape(visibleCircles);
            default:
                return ChartElementRegion.Intersect(shape.Bounds, clip) is null ? null : shape;
        }
    }

    private static (LayoutPoint, LayoutPoint)? ClipSegment(LayoutPoint a, LayoutPoint b, LayoutRect clip)
    {
        if (!double.IsFinite(a.X) || !double.IsFinite(a.Y) || !double.IsFinite(b.X) || !double.IsFinite(b.Y))
            return null;

        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        double start = 0, end = 1;
        bool Edge(double p, double q)
        {
            if (p == 0)
                return q >= 0;
            var t = q / p;
            if (p < 0)
                start = Math.Max(start, t);
            else
                end = Math.Min(end, t);
            return start <= end;
        }

        if (!Edge(-dx, a.X - clip.Left) || !Edge(dx, clip.Right - a.X) ||
            !Edge(-dy, a.Y - clip.Top) || !Edge(dy, clip.Bottom - a.Y))
            return null;

        return (new LayoutPoint(a.X + start * dx, a.Y + start * dy),
            new LayoutPoint(a.X + end * dx, a.Y + end * dy));
    }

    private static List<LayoutPoint> ClipEdge(
        List<LayoutPoint> points, Func<LayoutPoint, bool> inside, Func<LayoutPoint, LayoutPoint, LayoutPoint> intersection)
    {
        var result = new List<LayoutPoint>();
        if (points.Count == 0)
            return result;

        var previous = points[^1];
        foreach (var current in points)
        {
            if (inside(current) != inside(previous))
                result.Add(intersection(previous, current));
            if (inside(current))
                result.Add(current);
            previous = current;
        }
        return result;
    }

    private static LayoutPoint AtX(LayoutPoint a, LayoutPoint b, double x) =>
        new(x, a.Y + (b.Y - a.Y) * ((x - a.X) / (b.X - a.X)));

    private static LayoutPoint AtY(LayoutPoint a, LayoutPoint b, double y) =>
        new(a.X + (b.X - a.X) * ((y - a.Y) / (b.Y - a.Y)), y);
}
