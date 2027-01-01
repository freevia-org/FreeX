using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>One visible face of a projected 3-D column shape: its outline and a light factor (1 = the series colour).</summary>
public readonly record struct ChartShapeFace(IReadOnlyList<LayoutPoint> Points, double Shade);

/// <summary>
/// Projects Excel's 3-D column shapes (box, cylinder, cone, pyramid and the "to max" truncated
/// variants) onto a 2-D drawing surface. The solid is described by three vectors in the target
/// coordinate system, so the same geometry serves pixel hosts (Avalonia, PDF) and data-space hosts
/// (WPF/OxyPlot):
/// <list type="bullet">
/// <item><c>origin</c>: the front, lower-left corner of the column's bounding box (the base, at the
/// category slot start).</item>
/// <item><c>width</c>: the front edge along the category axis.</item>
/// <item><c>height</c>: base to tip along the value axis (points down for a negative column).</item>
/// <item><c>depth</c>: the oblique depth offset Excel's default 3-D view adds (towards the back).</item>
/// </list>
/// The projection is parallel, so a face is visible exactly when its projected winding matches the
/// front face's; the visible faces of a convex solid never overlap, so they can be painted in any order.
/// </summary>
public static class ChartBarShapeGeometry
{
    private const int RoundSegments = 40;
    private const double CapShade = 0.82;

    /// <summary>
    /// The scale of a column's tip cross-section: 1 for boxes and cylinders, 0 for a full cone or
    /// pyramid, and for the "to max" variants the share of the solid left above the bar when the
    /// apex sits at the axis extreme (<paramref name="fullLength"/> from the base).
    /// </summary>
    public static double ResolveTipScale(ChartBarShape shape, double barLength, double fullLength) =>
        shape switch
        {
            ChartBarShape.Box or ChartBarShape.Cylinder => 1,
            ChartBarShape.Cone or ChartBarShape.Pyramid => 0,
            _ => fullLength > 0 && double.IsFinite(fullLength)
                ? Math.Clamp(1 - (Math.Abs(barLength) / fullLength), 0, 1)
                : 0,
        };

    public static IReadOnlyList<ChartShapeFace> BuildFaces(
        ChartBarShape shape,
        LayoutPoint origin,
        LayoutPoint width,
        LayoutPoint height,
        LayoutPoint depth,
        double tipScale)
    {
        tipScale = double.IsFinite(tipScale) ? Math.Clamp(tipScale, 0, 1) : 1;
        if (shape is ChartBarShape.Box or ChartBarShape.Cylinder)
            tipScale = 1;
        else if (shape is ChartBarShape.Cone or ChartBarShape.Pyramid)
            tipScale = 0;

        var projector = new Projector(origin, width, height, depth);
        // The front face (local y = -1, outward normal -y) is always turned towards the viewer.
        var reference = Math.Sign(SignedArea(projector.Project(
        [
            new(-1, -1, 0), new(1, -1, 0), new(1, -1, 1), new(-1, -1, 1),
        ])));
        if (reference == 0)
            return [];

        var round = shape is ChartBarShape.Cylinder or ChartBarShape.Cone or ChartBarShape.ConeToMax;
        var corners = round ? RoundSegments : 4;
        var lateral = new List<(Vector3[] Face, Vector3 Normal)>(corners);
        for (var i = 0; i < corners; i++)
        {
            var (a, b, normal) = round ? RoundEdge(i) : SquareEdge(i);
            var face = tipScale > 0
                ? new[] { At(a, 1, 0), At(b, 1, 0), At(b, tipScale, 1), At(a, tipScale, 1) }
                : new[] { At(a, 1, 0), At(b, 1, 0), new Vector3(0, 0, 1) };
            lateral.Add((face, normal));
        }

        var faces = new List<ChartShapeFace>(corners + 2);
        foreach (var (face, normal) in lateral)
        {
            var projected = projector.Project(face);
            if (IsVisible(projected, reference))
                faces.Add(new ChartShapeFace(projected, LateralShade(normal, round)));
        }

        // Caps: the base (outward -z) and, unless the solid ends in an apex, the tip (outward +z).
        var baseCap = new Vector3[corners];
        for (var i = 0; i < corners; i++)
            baseCap[i] = At(round ? RoundEdge(corners - 1 - i).A : SquareCorner(corners - 1 - i), 1, 0);
        var baseProjected = projector.Project(baseCap);
        if (IsVisible(baseProjected, reference))
            faces.Add(new ChartShapeFace(baseProjected, CapShade));

        if (tipScale > 0)
        {
            var tipCap = new Vector3[corners];
            for (var i = 0; i < corners; i++)
                tipCap[i] = At(round ? RoundEdge(i).A : SquareCorner(i), tipScale, 1);
            var tipProjected = projector.Project(tipCap);
            if (IsVisible(tipProjected, reference))
                faces.Add(new ChartShapeFace(tipProjected, CapShade));
        }

        return faces;
    }

    /// <summary>
    /// Resolves the same category and value offsets used by the desktop 3-D bar renderer
    /// into screen coordinates. Negative horizontal bars project toward the negative axis.
    /// </summary>
    public static LayoutPoint? ResolveChartDepth(ChartLayout layout, bool horizontal, Chart3DViewModel? view = null)
    {
        if (layout.CategoryAxis?.Scale is not { } category || layout.ValueAxis?.Scale is not { } value)
            return null;
        var magnitude = layout.Series.SelectMany(series => series.Bars)
            .Select(bar => Math.Abs(bar.Value)).Where(double.IsFinite).DefaultIfEmpty(0).Max();
        var categorySpan = category.Maximum - category.Minimum;
        var valueSpan = value.Maximum - value.Minimum;
        if (categorySpan <= 0 || valueSpan <= 0 || magnitude <= 0)
            return null;
        var categoryUnit = (category.ScreenMax - category.ScreenMin) / categorySpan;
        var valueUnit = (value.ScreenMax - value.ScreenMin) / valueSpan;
        var factors = ThreeDDepthProjection.ResolveFactors(view);
        return horizontal
            ? new LayoutPoint(magnitude * 0.022 * valueUnit * factors.X, -0.14 * categoryUnit * factors.Y)
            : new LayoutPoint(0.08 * categoryUnit * factors.X, magnitude * 0.045 * valueUnit * factors.Y);
    }

    public static LayoutPoint? ResolveBarDepth(LayoutPoint? depth, bool horizontal, double value) =>
        depth is { } d && horizontal && value < 0 ? new LayoutPoint(-d.X, d.Y) : depth;

    /// <summary>Builds the visible box facets using the projected depth of the chart.</summary>
    public static (IReadOnlyList<LayoutPoint> Side, IReadOnlyList<LayoutPoint> Top) BuildBoxPixelFacets(
        LayoutRect rect, LayoutPoint depth)
    {
        var side = depth.X < 0 ? rect.Left : rect.Right;
        var edge = depth.Y > 0 ? rect.Bottom : rect.Top;
        return (
            [new(side, rect.Bottom), new(side, rect.Top),
             new(side + depth.X, rect.Top + depth.Y), new(side + depth.X, rect.Bottom + depth.Y)],
            [new(rect.Left, edge), new(rect.Right, edge),
             new(rect.Right + depth.X, edge + depth.Y), new(rect.Left + depth.X, edge + depth.Y)]);
    }

    /// <summary>Side and top faces of a box-shaped 3-D bar, in paint order around its front face.</summary>
    public static (IReadOnlyList<LayoutPoint> Side, IReadOnlyList<LayoutPoint> Top) BuildBoxPixelFacets(LayoutRect rect)
    {
        var (x, y) = ResolvePixelDepth(rect);
        return (
            [new(rect.Right, rect.Bottom), new(rect.Right, rect.Top),
             new(rect.Right + x, rect.Top - y), new(rect.Right + x, rect.Bottom - y)],
            [new(rect.Left, rect.Top), new(rect.Right, rect.Top),
             new(rect.Right + x, rect.Top - y), new(rect.Left + x, rect.Top - y)]);
    }

    /// <summary>Darkens a projected facet using the pixel renderers' channel truncation.</summary>
    public static CellColor ShadePixelFacet(CellColor color, double factor) =>
        new((byte)Math.Clamp(color.R * factor, 0, 255),
            (byte)Math.Clamp(color.G * factor, 0, 255),
            (byte)Math.Clamp(color.B * factor, 0, 255));

    /// <summary>
    /// The oblique depth offset (right, up) of a laid-out 3-D column/bar front face in pixels, as the
    /// pixel hosts draw Excel's default 3-D view: a quarter of the face width, clamped to 4-12 px.
    /// </summary>
    public static (double X, double Y) ResolvePixelDepth(LayoutRect rect)
    {
        var x = Math.Clamp(rect.Width * 0.25, 4, 12);
        var y = Math.Clamp(x * 0.8, 3, 10);
        return (x, y);
    }

    /// <summary>
    /// The visible faces of a laid-out 3-D column (<paramref name="horizontal"/> false) or bar whose
    /// front face is <paramref name="rect"/>, in pixel space (y down), for a non-box shape. The
    /// "to max" shapes run their apex to the edge of <paramref name="plotArea"/> the bar grows towards.
    /// </summary>
    public static IReadOnlyList<ChartShapeFace> BuildPixelFaces(
        ChartBarShape shape,
        bool horizontal,
        LayoutRect rect,
        double value,
        LayoutRect plotArea,
        LayoutPoint? chartDepth = null)
    {
        var (depthX, depthY) = ResolvePixelDepth(horizontal ? new LayoutRect(0, 0, rect.Height, rect.Width) : rect);
        var depth = ResolveBarDepth(chartDepth, horizontal, value) ?? new LayoutPoint(depthX, -depthY);
        var negative = value < 0;
        LayoutPoint origin, width, height;
        double fullLength;
        if (!horizontal)
        {
            origin = new LayoutPoint(rect.Left, negative ? rect.Top : rect.Bottom);
            width = new LayoutPoint(rect.Width, 0);
            height = new LayoutPoint(0, negative ? rect.Height : -rect.Height);
            fullLength = negative ? plotArea.Bottom - rect.Top : rect.Bottom - plotArea.Top;
        }
        else
        {
            origin = new LayoutPoint(negative ? rect.Right : rect.Left, rect.Bottom);
            width = new LayoutPoint(0, -rect.Height);
            height = new LayoutPoint(negative ? -rect.Width : rect.Width, 0);
            fullLength = negative ? rect.Right - plotArea.Left : plotArea.Right - rect.Left;
        }

        var length = horizontal ? rect.Width : rect.Height;
        return BuildFaces(shape, origin, width, height, depth, ResolveTipScale(shape, length, fullLength));
    }

    /// <summary>Outer silhouette of the projected convex solid, without internal face seams.</summary>
    public static IReadOnlyList<LayoutPoint> Outline(IReadOnlyList<ChartShapeFace> faces)
    {
        var points = faces.SelectMany(face => face.Points).Distinct()
            .OrderBy(point => point.X).ThenBy(point => point.Y).ToArray();
        if (points.Length < 3) return points;

        static double Cross(LayoutPoint a, LayoutPoint b, LayoutPoint c) =>
            (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

        var hull = new List<LayoutPoint>();
        foreach (var point in points)
        {
            while (hull.Count >= 2 && Cross(hull[^2], hull[^1], point) <= 0)
                hull.RemoveAt(hull.Count - 1);
            hull.Add(point);
        }
        var lowerCount = hull.Count;
        for (var i = points.Length - 2; i >= 0; i--)
        {
            var point = points[i];
            while (hull.Count > lowerCount && Cross(hull[^2], hull[^1], point) <= 0)
                hull.RemoveAt(hull.Count - 1);
            hull.Add(point);
        }
        hull.RemoveAt(hull.Count - 1);
        return hull;
    }

    /// <summary>Scales a colour channel-wise by <paramref name="shade"/> (the face light factor).</summary>
    public static CellColor Shade(CellColor color, double shade) =>
        new(
            (byte)Math.Clamp(Math.Round(color.R * shade), 0, 255),
            (byte)Math.Clamp(Math.Round(color.G * shade), 0, 255),
            (byte)Math.Clamp(Math.Round(color.B * shade), 0, 255));

    private static Vector3 At(Vector3 crossSection, double scale, double z) =>
        new(crossSection.X * scale, crossSection.Y * scale, z);

    // Counter-clockwise (seen from +z) edge i of the unit circle, with its outward normal.
    private static (Vector3 A, Vector3 B, Vector3 Normal) RoundEdge(int i)
    {
        var a = 2 * Math.PI * i / RoundSegments;
        var b = 2 * Math.PI * (i + 1) / RoundSegments;
        var mid = (a + b) / 2;
        return (new(Math.Cos(a), Math.Sin(a), 0), new(Math.Cos(b), Math.Sin(b), 0), new(Math.Cos(mid), Math.Sin(mid), 0));
    }

    private static Vector3 SquareCorner(int i) => (i % 4) switch
    {
        0 => new(-1, -1, 0),
        1 => new(1, -1, 0),
        2 => new(1, 1, 0),
        _ => new(-1, 1, 0),
    };

    // Counter-clockwise edge i of the unit square: front, right, back, left.
    private static (Vector3 A, Vector3 B, Vector3 Normal) SquareEdge(int i) =>
        (SquareCorner(i), SquareCorner(i + 1), (i % 4) switch
        {
            0 => new(0, -1, 0),
            1 => new(1, 0, 0),
            2 => new(0, 1, 0),
            _ => new(-1, 0, 0),
        });

    // Light from the front-left, as in Excel's default 3-D lighting: the front face keeps nearly the
    // series colour, the right side darkens to the same factor the box renderer uses for its side face.
    private static double LateralShade(Vector3 normal, bool round)
    {
        if (!round)
        {
            return normal switch
            {
                { Y: < -0.5 } => 1.0,
                { X: > 0.5 } => 0.66,
                { X: < -0.5 } => 0.9,
                _ => 0.6,
            };
        }

        const double lightX = -0.5;
        const double lightY = -0.866;
        var dot = (normal.X * lightX) + (normal.Y * lightY);
        return 0.62 + (0.43 * Math.Clamp((dot + 0.35) / 1.35, 0, 1));
    }

    private static bool IsVisible(IReadOnlyList<LayoutPoint> projected, int reference)
    {
        var area = SignedArea(projected);
        return Math.Sign(area) == reference && Math.Abs(area) > 1e-12;
    }

    internal static double SignedArea(IReadOnlyList<LayoutPoint> points)
    {
        var sum = 0.0;
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            var q = points[(i + 1) % points.Count];
            sum += (p.X * q.Y) - (q.X * p.Y);
        }

        return sum / 2;
    }

    private readonly record struct Vector3(double X, double Y, double Z);

    private readonly struct Projector(LayoutPoint origin, LayoutPoint width, LayoutPoint height, LayoutPoint depth)
    {
        // Local x, y in [-1, 1] across the width/depth; z in [0, 1] from base to tip.
        public LayoutPoint[] Project(IReadOnlyList<Vector3> points)
        {
            var result = new LayoutPoint[points.Count];
            for (var i = 0; i < points.Count; i++)
            {
                var p = points[i];
                var u = (p.X + 1) / 2;
                var v = (p.Y + 1) / 2;
                result[i] = new LayoutPoint(
                    origin.X + (width.X * u) + (depth.X * v) + (height.X * p.Z),
                    origin.Y + (width.Y * u) + (depth.Y * v) + (height.Y * p.Z));
            }

            return result;
        }
    }
}
