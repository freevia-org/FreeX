using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>Portable marker geometry in the same local DIP coordinates as the stroked path.</summary>
public sealed record ShapeLineEndMarker(ShapeGeometry Geometry, bool Filled);

public static class ShapeLineEndRenderPlanner
{
    public static IReadOnlyList<ShapeLineEndMarker> Plan(
        ShapeGeometry geometry, IReadOnlyList<LayoutPoint>? route, ResolvedOutline outline,
        IReadOnlyList<ShapePathPaint>? paths = null)
    {
        var (begin, end, width) = outline switch
        {
            ResolvedOutline.Visible v => (v.BeginLineEnd, v.EndLineEnd, v.WidthDip),
            ResolvedOutline.Gradient v => (v.BeginLineEnd, v.EndLineEnd, v.WidthDip),
            _ => (null, null, 0d)
        };
        if ((begin is null && end is null) || !double.IsFinite(width) || width <= 0)
            return [];

        var markers = new List<ShapeLineEndMarker>();
        if (route is { Count: >= 2 })
        {
            Add(begin, route[0], route.Skip(1), width, markers);
            Add(end, route[^1], route.Reverse().Skip(1), width, markers);
            return markers;
        }

        if (paths is not null)
        {
            foreach (var path in paths)
                if (path.Stroke)
                    markers.AddRange(Plan(path.Geometry, null, outline));
            return markers;
        }

        foreach (var contour in geometry.Contours)
        {
            if (contour.Closed || contour.Segments.Count == 0)
                continue;

            var points = new List<LayoutPoint> { contour.Start };
            var previous = contour.Start;
            foreach (var original in contour.Segments)
            {
                var segments = original.Kind == ShapeSegmentKind.Arc
                    ? ShapeArcToBezier.Convert(previous, original)
                    : [original];
                foreach (var segment in segments)
                {
                    if (segment.Kind == ShapeSegmentKind.CubicBezier)
                    {
                        points.Add(segment.Control1);
                        points.Add(segment.Control2);
                    }
                    points.Add(segment.End);
                }
                previous = original.End;
            }
            Add(begin, points[0], points.Skip(1), width, markers);
            Add(end, points[^1], points.AsEnumerable().Reverse().Skip(1), width, markers);
        }
        return markers;
    }

    private static void Add(ShapeLineEnd? marker, LayoutPoint tip, IEnumerable<LayoutPoint> adjacent,
        double stroke, List<ShapeLineEndMarker> result)
    {
        if (marker is null || !double.IsFinite(tip.X) || !double.IsFinite(tip.Y))
            return;

        foreach (var point in adjacent)
        {
            var dx = tip.X - point.X;
            var dy = tip.Y - point.Y;
            var distance = Math.Sqrt(dx * dx + dy * dy);
            if (!double.IsFinite(distance) || distance < 1e-8)
                continue;

            var ux = dx / distance;
            var uy = dy / distance;
            var length = stroke * Scale(marker.Length);
            var halfWidth = stroke * Scale(marker.Width) / 2;
            LayoutPoint At(double back, double side) =>
                new(tip.X - ux * back - uy * side, tip.Y - uy * back + ux * side);

            if (marker.Kind == ShapeLineEndKind.Oval)
            {
                const double k = 0.5522847498307936;
                var mid = length / 2;
                var start = At(0, 0);
                var segments = new[]
                {
                    ShapeSegment.BezierTo(At(0, k * halfWidth), At(mid - k * mid, halfWidth), At(mid, halfWidth)),
                    ShapeSegment.BezierTo(At(mid + k * mid, halfWidth), At(length, k * halfWidth), At(length, 0)),
                    ShapeSegment.BezierTo(At(length, -k * halfWidth), At(mid + k * mid, -halfWidth), At(mid, -halfWidth)),
                    ShapeSegment.BezierTo(At(mid - k * mid, -halfWidth), At(0, -k * halfWidth), start)
                };
                result.Add(new(new ShapeGeometry([new ShapeContour(start, segments, true, true)]), true));
                return;
            }

            var vertices = marker.Kind switch
            {
                ShapeLineEndKind.Triangle => new[] { tip, At(length, halfWidth), At(length, -halfWidth) },
                ShapeLineEndKind.Stealth => [tip, At(length, halfWidth), At(length * 0.7, 0), At(length, -halfWidth)],
                ShapeLineEndKind.Diamond => [tip, At(length / 2, halfWidth), At(length, 0), At(length / 2, -halfWidth)],
                ShapeLineEndKind.Arrow => [At(length, halfWidth), tip, At(length, -halfWidth)],
                _ => Array.Empty<LayoutPoint>()
            };
            if (vertices.Length == 0)
                return;
            var filled = marker.Kind != ShapeLineEndKind.Arrow;
            var contour = new ShapeContour(vertices[0], vertices.Skip(1).Select(ShapeSegment.LineTo).ToArray(), filled, filled);
            result.Add(new(new ShapeGeometry([contour]), filled));
            return;
        }
    }

    private static double Scale(ShapeLineEndSize? size) => size switch
    {
        ShapeLineEndSize.Small => 2,
        ShapeLineEndSize.Large => 5,
        _ => 3
    };
}
