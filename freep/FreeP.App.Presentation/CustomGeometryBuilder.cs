using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>
/// Builds <see cref="ShapeGeometry"/> from custom geometry path data (<see cref="CustomGeometryPath"/>).
/// Lives in FreeP.App.Presentation because it depends on both Free.Shared.Drawing and FreeP.Core.Model,
/// and Free.Shared.Drawing must not depend on FreeP.Core.Model.
/// </summary>
public static class CustomGeometryBuilder
{
    /// <summary>
    /// Builds a <see cref="ShapeGeometry"/> from a list of custom geometry paths.
    /// Each path is mapped from its own w×h coordinate space to <paramref name="bounds"/>.
    /// </summary>
    public static ShapeGeometry BuildCustom(
        IReadOnlyList<CustomGeometryPath> paths,
        LayoutRect bounds)
    {
        if (paths.Count == 0) return ShapeGeometry.Empty;

        var contours = new List<ShapeContour>();
        bool needsWinding = false;
        foreach (var path in paths)
        {
            double pw = path.PathW > 0 ? path.PathW : Math.Max(1, bounds.Width);
            double ph = path.PathH > 0 ? path.PathH : Math.Max(1, bounds.Height);

            // Scale factors: path-space → DIP bounds
            double scaleX = bounds.Width  / pw;
            double scaleY = bounds.Height / ph;

            LayoutPoint Map(double x, double y) =>
                new(bounds.Left + x * scaleX, bounds.Top + y * scaleY);

            LayoutPoint currentPos = new(bounds.Left, bounds.Top);
            LayoutPoint? figureStart = null;
            var segments = new List<ShapeSegment>();
            bool inFigure = false;

            foreach (var seg in path.Segments)
            {
                if (!inFigure && seg.Kind != CustomSegmentKind.MoveTo && seg.Kind != CustomSegmentKind.Close)
                {
                    figureStart = currentPos;
                    inFigure = true;
                }
                switch (seg.Kind)
                {
                    case CustomSegmentKind.MoveTo:
                    {
                        if (inFigure && figureStart.HasValue && segments.Count > 0)
                        {
                            contours.Add(new ShapeContour(figureStart.Value, segments.ToList(),
                                Closed: false, Filled: path.Fill));
                            segments.Clear();
                        }
                        currentPos = Map(seg.X, seg.Y);
                        figureStart = currentPos;
                        inFigure = true;
                        break;
                    }
                    case CustomSegmentKind.LineTo:
                    {
                        var end = Map(seg.X, seg.Y);
                        segments.Add(ShapeSegment.LineTo(end));
                        currentPos = end;
                        break;
                    }
                    case CustomSegmentKind.CubicBezTo:
                    {
                        var c1 = Map(seg.X,  seg.Y);
                        var c2 = Map(seg.X1, seg.Y1);
                        var ep = Map(seg.X2, seg.Y2);
                        segments.Add(ShapeSegment.BezierTo(c1, c2, ep));
                        currentPos = ep;
                        break;
                    }
                    case CustomSegmentKind.QuadBezTo:
                    {
                        // Elevate quadratic to cubic: P1 = cp + 2/3*(qcp-cp); P2 = ep + 2/3*(qcp-ep)
                        var qcp = Map(seg.X, seg.Y);
                        var ep  = Map(seg.X1, seg.Y1);
                        var c1 = new LayoutPoint(
                            currentPos.X + 2.0/3.0 * (qcp.X - currentPos.X),
                            currentPos.Y + 2.0/3.0 * (qcp.Y - currentPos.Y));
                        var c2 = new LayoutPoint(
                            ep.X + 2.0/3.0 * (qcp.X - ep.X),
                            ep.Y + 2.0/3.0 * (qcp.Y - ep.Y));
                        segments.Add(ShapeSegment.BezierTo(c1, c2, ep));
                        currentPos = ep;
                        break;
                    }
                    case CustomSegmentKind.ArcTo:
                    {
                        // OOXML arcTo: from currentPos, with radii wR/hR (in path-space),
                        // start angle stAng (degrees), sweep swAng (degrees).
                        // Evaluate rays in path space before scaling into the shape bounds.
                        double wR = seg.WR * scaleX;
                        double hR = seg.HR * scaleY;
                        if (!DrawingMlCustomArc.IsFinite(seg))
                            break;
                        double sweep = DrawingMlCustomArc.BoundedSweep(seg.SwAng);
                        needsWinding |= Math.Abs(sweep) > 360;
                        double startAngle = seg.StAng % 360;
                        var startOffset = DrawingMlCustomArc.Offset(seg.WR, seg.HR, startAngle);
                        double cx = currentPos.X - startOffset.X * scaleX;
                        double cy = currentPos.Y - startOffset.Y * scaleY;
                        // Endpoint arcs cannot represent a full turn: their coincident
                        // endpoints are treated as an empty arc by native renderers.
                        int count = Math.Abs(sweep) >= 360 ? (int)Math.Ceiling(Math.Abs(sweep) / 90) : 1;
                        var start = currentPos;
                        for (int i = 1; i <= count; i++)
                        {
                            var offset = DrawingMlCustomArc.Offset(seg.WR, seg.HR, startAngle + sweep * i / count);
                            bool atStart = i == count && sweep % 360 == 0;
                            var endPt = atStart ? start : new LayoutPoint(
                                cx + offset.X * scaleX, cy + offset.Y * scaleY);
                            segments.Add(ShapeSegment.ArcTo(endPt, Math.Abs(wR), Math.Abs(hR),
                                sweep >= 0, count == 1 && Math.Abs(sweep) > 180));
                            currentPos = endPt;
                        }
                        break;
                    }
                    case CustomSegmentKind.Close:
                    {
                        if (inFigure && figureStart.HasValue)
                        {
                            currentPos = figureStart.Value;
                            contours.Add(new ShapeContour(figureStart.Value, segments.ToList(),
                                Closed: true, Filled: path.Fill));
                            segments.Clear();
                            inFigure = false;
                            figureStart = null;
                        }
                        break;
                    }
                }
            }

            // Flush any open figure
            if (inFigure && figureStart.HasValue && segments.Count > 0)
            {
                contours.Add(new ShapeContour(figureStart.Value, segments.ToList(),
                    Closed: false, Filled: path.Fill));
            }
        }

        return contours.Count > 0 ? new ShapeGeometry(contours) { UseNonZeroFill = needsWinding } : ShapeGeometry.Empty;
    }
}
