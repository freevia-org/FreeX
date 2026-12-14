using FreeX.App.Presentation.Text;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>What a surface-chart primitive draws, which decides its paint (see <see cref="SurfaceChartPlanner.ResolvePaint"/>).</summary>
public enum SurfacePrimitiveRole
{
    /// <summary>An outline of a back wall or the floor of the 3-D box (or the contour plot border).</summary>
    Wall,
    /// <summary>A value gridline on a back wall.</summary>
    Gridline,
    /// <summary>A filled piece of the surface lying inside one value band.</summary>
    BandFill,
    /// <summary>A wireframe line (or contour line) piece lying inside one value band.</summary>
    BandLine,
    /// <summary>The thin data-grid line drawn over a filled 3-D surface.</summary>
    MeshLine,
}

/// <summary>One drawable piece of a surface chart, in plot pixels and painting order.</summary>
public sealed record SurfacePrimitive(SurfacePrimitiveRole Role, IReadOnlyList<LayoutPoint> Points, int BandIndex = -1)
{
    public bool Closed => Role is SurfacePrimitiveRole.Wall or SurfacePrimitiveRole.BandFill;
}

/// <summary>A value band of a surface chart: Excel colours the surface by these ranges and lists them in the legend.</summary>
public readonly record struct SurfaceBand(double Lower, double Upper, string Label);

/// <summary>
/// A free-standing text label (axis labels of the projected 3-D surface box). The text box is
/// placed so that the point <paramref name="Anchor"/> sits at the fraction
/// (<paramref name="AlignX"/>, <paramref name="AlignY"/>) of its width/height: (1, 0.5) is
/// right-aligned and vertically centred on the anchor.
/// </summary>
public readonly record struct ChartFreeLabel(string Text, LayoutPoint Anchor, double AlignX, double AlignY, double FontSize)
{
    public LayoutRect Bounds(TextSize size) =>
        new(Anchor.X - (size.Width * AlignX), Anchor.Y - (size.Height * AlignY), size.Width, size.Height);
}

/// <summary>Paint for one surface primitive.</summary>
public readonly record struct SurfacePaint(CellColor? Fill, CellColor? Stroke, double StrokeThickness);

/// <summary>The laid-out surface: value bands, primitives in painting order and the axis labels.</summary>
public sealed class SurfaceGeometry
{
    public required IReadOnlyList<SurfaceBand> Bands { get; init; }
    public required IReadOnlyList<SurfacePrimitive> Primitives { get; init; }
    public required IReadOnlyList<ChartFreeLabel> Labels { get; init; }
}

/// <summary>
/// Excel's surface chart family: 3-D Surface, Wireframe 3-D Surface, Contour and Wireframe Contour.
/// The data grid (categories across, series in depth) is coloured by value bands, one per major unit
/// of the value axis, each in the next series colour, and the legend lists the bands. 3-D surfaces are
/// projected with the chart's <c>view3D</c> rotation (Excel default X 15°, Y 20°) inside a box with
/// gridded back walls; contour charts are the same surface seen from straight above.
/// </summary>
public static class SurfaceChartPlanner
{
    private const int MaximumBands = 48;
    private const double DefaultRotationX = 15;
    private const double DefaultRotationY = 20;
    private const double BoxHeight = 0.8;
    private const double LabelGap = 6;
    private static readonly CellColor WallColor = new(0xD9, 0xD9, 0xD9);

    public static bool IsSurface(ChartType type) => type is ChartType.Surface or ChartType.ThreeDSurface;

    /// <summary>The value bands for the plotted data (empty when nothing numeric is plotted).</summary>
    public static IReadOnlyList<SurfaceBand> BuildBands(ChartModel chart, IReadOnlyList<ChartSeriesData> series)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(series);
        if (!TryResolveScale(chart, series, out var minimum, out var maximum, out var major))
            return [];

        var count = (int)Math.Ceiling(((maximum - minimum) / major) - 1e-9);
        count = Math.Clamp(count, 1, MaximumBands);
        var bands = new List<SurfaceBand>(count);
        for (var i = 0; i < count; i++)
        {
            var lower = minimum + (i * major);
            var upper = i == count - 1 ? maximum : minimum + ((i + 1) * major);
            bands.Add(new SurfaceBand(lower, upper, $"{FormatValue(chart, lower)}-{FormatValue(chart, upper)}"));
        }

        return bands;
    }

    public static CellColor ResolveBandColor(IReadOnlyList<CellColor> palette, int bandIndex) =>
        palette.Count == 0 ? WallColor : palette[Math.Abs(bandIndex) % palette.Count];

    public static CellColor ResolveBandColor(
        IReadOnlyList<CellColor> palette,
        int bandIndex,
        ChartModel? chart,
        WorkbookTheme? theme)
    {
        var format = chart?.SurfaceBandFormats.FirstOrDefault(band => band.Index == bandIndex)?.Format;
        return (theme is null ? format?.FillColor : format?.ResolveFillColor(theme))
            ?? ResolveBandColor(palette, bandIndex);
    }

    public static CellColor? ResolveBandFillColor(
        IReadOnlyList<CellColor> palette,
        int bandIndex,
        ChartModel? chart,
        WorkbookTheme? theme)
    {
        var format = chart?.SurfaceBandFormats.FirstOrDefault(band => band.Index == bandIndex)?.Format;
        return format?.NoFill == true
            ? null
            : ResolveBandColor(palette, bandIndex, chart, theme);
    }

    public static SurfacePaint ResolvePaint(SurfacePrimitive primitive, IReadOnlyList<CellColor> palette) =>
        ResolvePaint(primitive, palette, chart: null, theme: null);

    public static SurfacePaint ResolvePaint(
        SurfacePrimitive primitive,
        IReadOnlyList<CellColor> palette,
        ChartModel? chart,
        WorkbookTheme? theme)
    {
        if (primitive.Role is SurfacePrimitiveRole.Wall or SurfacePrimitiveRole.Gridline)
            return new(null, WallColor, 0.75);

        var fallback = ResolveBandColor(palette, primitive.BandIndex);
        var format = chart?.SurfaceBandFormats.FirstOrDefault(band => band.Index == primitive.BandIndex)?.Format;
        var fill = ResolveBandFillColor(palette, primitive.BandIndex, chart, theme);
        var border = theme is null ? format?.BorderColor : format?.ResolveBorderColor(theme);
        var thickness = format?.BorderThickness;

        return primitive.Role switch
        {
            SurfacePrimitiveRole.BandFill => new(fill, border ?? fill ?? fallback, thickness ?? 0.5),
            SurfacePrimitiveRole.BandLine => new(null, border ?? fallback, thickness ?? 1.25),
            _ => new(null, border ?? ChartBarShapeGeometry.Shade(fallback, 0.72), thickness ?? 0.5),
        };
    }

    public static SurfaceGeometry Build(
        ChartModel chart,
        IReadOnlyList<ChartSeriesData> series,
        IReadOnlyList<string> categories,
        LayoutRect plot,
        ITextMeasurer measurer)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(measurer);

        var bands = BuildBands(chart, series);
        var categoryCount = Math.Max(categories.Count, series.Count == 0 ? 0 : series.Max(s => s.Values.Count));
        if (bands.Count == 0 || series.Count == 0 || categoryCount == 0 || plot.Width <= 0 || plot.Height <= 0)
            return new SurfaceGeometry { Bands = bands, Primitives = [], Labels = [] };

        var minimum = bands[0].Lower;
        var maximum = bands[^1].Upper;
        // OOXML defines an omitted c:hPercent as automatic scaling: the 3-D plot height
        // follows the plot-area height/width ratio. An authored hPercent is an explicit
        // scale and must remain independent of the plot rectangle.
        var automaticHeightScale = plot.Height / plot.Width;
        var builder = new Builder(chart, bands, minimum, maximum, chart.Type == ChartType.ThreeDSurface, automaticHeightScale);
        builder.AddWalls();
        builder.AddSurface(series, categoryCount);
        builder.AddLabels(series, categories, categoryCount);
        return builder.Finish(plot, measurer);
    }

    private static bool TryResolveScale(
        ChartModel chart,
        IReadOnlyList<ChartSeriesData> series,
        out double minimum,
        out double maximum,
        out double major)
    {
        minimum = maximum = major = 0;
        var any = false;
        var dataMin = double.MaxValue;
        var dataMax = double.MinValue;
        foreach (var s in series)
        {
            foreach (var value in s.Values)
            {
                if (value is not { } v || !double.IsFinite(v))
                    continue;
                any = true;
                dataMin = Math.Min(dataMin, v);
                dataMax = Math.Max(dataMax, v);
            }
        }

        if (!any)
            return false;

        var auto = ExcelAxisAutoScale.Compute(dataMin, dataMax);
        minimum = chart.YAxisMinimum is { } min && double.IsFinite(min) ? min : auto.Minimum;
        maximum = chart.YAxisMaximum is { } max && double.IsFinite(max) ? max : auto.Maximum;
        if (!(maximum > minimum))
            maximum = minimum + (auto.MajorUnit > 0 ? auto.MajorUnit : 1);
        major = chart.YAxisMajorUnit is { } unit && unit > 0 && double.IsFinite(unit)
            ? unit
            : ExcelAxisAutoScale.ChooseMajorUnitForRange(minimum, maximum);
        if (!(major > 0) || !double.IsFinite(major))
            major = (maximum - minimum) / 5;
        if ((maximum - minimum) / major > MaximumBands)
            major = (maximum - minimum) / MaximumBands;
        return true;
    }

    private static string FormatValue(ChartModel chart, double value)
    {
        if (Math.Abs(value) < 1e-12)
            value = 0;
        return !string.IsNullOrEmpty(chart.YAxisNumberFormatCode)
            ? NumberFormatter.Format(new NumberValue(value), chart.YAxisNumberFormatCode)
            : ChartDataLabelTextPlanner.FormatAxisValue(chart.YAxisNumberFormat, value);
    }

    private readonly record struct Point3(double X, double Y, double V);

    private readonly record struct PendingLabel(string Text, LayoutPoint Raw, double OffsetX, double OffsetY, double AlignX, double AlignY, double FontSize);

    private sealed class Builder
    {
        private readonly ChartModel _chart;
        private readonly IReadOnlyList<SurfaceBand> _bands;
        private readonly double _minimum;
        private readonly double _maximum;
        private readonly bool _threeD;
        private readonly bool _wireframe;
        private readonly double _cosY, _sinY, _cosX, _sinX, _depth, _height;
        private readonly double _cameraDistance;
        private readonly List<SurfacePrimitive> _primitives = [];
        private readonly List<PendingLabel> _labels = [];

        public Builder(ChartModel chart, IReadOnlyList<SurfaceBand> bands, double minimum, double maximum, bool threeD, double automaticHeightScale)
        {
            _chart = chart;
            _bands = bands;
            _minimum = minimum;
            _maximum = maximum;
            _threeD = threeD;
            _wireframe = chart.SurfaceWireframe;
            var view = chart.ThreeDView;
            var rotY = (view?.RotationY ?? DefaultRotationY) * Math.PI / 180;
            var rotX = Math.Clamp(view?.RotationX ?? DefaultRotationX, -90, 90) * Math.PI / 180;
            _cosY = Math.Cos(rotY);
            _sinY = Math.Sin(rotY);
            _cosX = Math.Cos(rotX);
            _sinX = Math.Sin(rotX);
            _depth = Math.Clamp((view?.DepthPercent ?? 100) / 100.0, 0.2, 20);
            _height = BoxHeight * (view?.HeightPercent is { } heightPercent
                ? Math.Clamp(heightPercent / 100.0, 0.05, 5)
                : automaticHeightScale);
            _cameraDistance = ResolvePerspectiveCameraDistance(chart, _threeD, _depth, _height, _cosY, _sinY, _cosX, _sinX);
        }

        private static double ResolvePerspectiveCameraDistance(
            ChartModel chart,
            bool threeD,
            double depth,
            double height,
            double cosY,
            double sinY,
            double cosX,
            double sinX)
        {
            var view = chart.ThreeDView;
            if (!threeD || view?.RightAngleAxes == true)
                return double.PositiveInfinity;

            // c:perspective uses the chart schema's 0..100 range and defaults to 30.
            // Some Office 2007 files contain the historical 0..200 doubled value; accept
            // that legacy range without changing the model value written back to the file.
            var storedPerspective = view?.Perspective ?? 30;
            var perspective = Math.Clamp(storedPerspective > 100 ? storedPerspective / 2.0 : storedPerspective, 0, 100);
            if (perspective <= 0)
                return double.PositiveInfinity;

            var depthValues = new List<double>(8);
            foreach (var x in new[] { -0.5, 0.5 })
            foreach (var y in new[] { -depth / 2, depth / 2 })
            foreach (var z in new[] { -height / 2, height / 2 })
            {
                var rotatedY = ((-x * sinY) + (y * cosY)) * cosX - (z * sinX);
                depthValues.Add(rotatedY);
            }

            var depthSpan = Math.Max(1e-9, depthValues.Max() - depthValues.Min());

            // Excel narrows the field of view as Perspective decreases. The camera-distance
            // curve follows the 0..100 chart perspective scale and keeps the nearest chart-box
            // corner in front of the camera for every supported rotation/depth setting.
            const double minimumDistanceInVolumeWidths = 0.75;
            const double maximumDistanceInVolumeWidths = 20;
            var a = 100 * maximumDistanceInVolumeWidths * minimumDistanceInVolumeWidths
                / (maximumDistanceInVolumeWidths - minimumDistanceInVolumeWidths);
            var b = -a / maximumDistanceInVolumeWidths;
            var distanceInVolumeWidths = a / (perspective - b);
            return distanceInVolumeWidths * 2 * depthSpan;
        }

        // Grid coordinates: x across the categories and y across the series, both in [0, 1]; v is
        // the (axis-clamped) data value. Contour charts look straight down with the first series at
        // the bottom, the way Excel draws its depth axis.
        private (LayoutPoint Screen, double Depth) Project(double x, double y, double v)
        {
            if (!_threeD)
                return (new LayoutPoint(x, 1 - y), 0);

            var z = (_maximum > _minimum ? (v - _minimum) / (_maximum - _minimum) : 0) - 0.5;
            var x0 = x - 0.5;
            var y0 = (y - 0.5) * _depth;
            var z0 = z * _height;
            var x1 = (x0 * _cosY) + (y0 * _sinY);
            var y1 = (-x0 * _sinY) + (y0 * _cosY);
            var y2 = (y1 * _cosX) - (z0 * _sinX);
            var z2 = (y1 * _sinX) + (z0 * _cosX);
            var perspectiveScale = double.IsPositiveInfinity(_cameraDistance)
                ? 1
                : _cameraDistance / (_cameraDistance + y2);
            return (new LayoutPoint(x1 * perspectiveScale, -z2 * perspectiveScale), y2);
        }

        private LayoutPoint Screen(double x, double y, double v) => Project(x, y, v).Screen;

        // How far a box face's outward normal points away from the viewer (> 0: a back face).
        private double FacingAway(double nx, double ny, double nz)
        {
            if (!_threeD)
                return nz < 0 ? 1 : -1;
            var y1 = (-nx * _sinY) + (ny * _cosY);
            return (y1 * _cosX) - (nz * _sinX);
        }

        public void AddWalls()
        {
            if (!_threeD)
            {
                _primitives.Add(new SurfacePrimitive(SurfacePrimitiveRole.Wall,
                    [Screen(0, 0, _minimum), Screen(1, 0, _minimum), Screen(1, 1, _minimum), Screen(0, 1, _minimum)]));
                return;
            }

            // Floor, then the vertical back walls with a gridline at every band boundary.
            if (FacingAway(0, 0, -1) > 0)
            {
                _primitives.Add(new SurfacePrimitive(SurfacePrimitiveRole.Wall,
                    [Screen(0, 0, _minimum), Screen(1, 0, _minimum), Screen(1, 1, _minimum), Screen(0, 1, _minimum)]));
            }

            foreach (var (nx, ny, a, b) in VerticalFaces())
            {
                if (FacingAway(nx, ny, 0) <= 0)
                    continue;
                _primitives.Add(new SurfacePrimitive(SurfacePrimitiveRole.Wall,
                    [Screen(a.X, a.Y, _minimum), Screen(b.X, b.Y, _minimum), Screen(b.X, b.Y, _maximum), Screen(a.X, a.Y, _maximum)]));
                for (var i = 1; i < _bands.Count; i++)
                {
                    var level = _bands[i].Lower;
                    _primitives.Add(new SurfacePrimitive(SurfacePrimitiveRole.Gridline,
                        [Screen(a.X, a.Y, level), Screen(b.X, b.Y, level)]));
                }
            }
        }

        private static IEnumerable<(double Nx, double Ny, LayoutPoint A, LayoutPoint B)> VerticalFaces()
        {
            yield return (0, -1, new(0, 0), new(1, 0));
            yield return (1, 0, new(1, 0), new(1, 1));
            yield return (0, 1, new(1, 1), new(0, 1));
            yield return (-1, 0, new(0, 1), new(0, 0));
        }

        public void AddSurface(IReadOnlyList<ChartSeriesData> series, int categoryCount)
        {
            // A single row or column still spans the box, the way Excel stretches a one-series surface.
            var rows = Math.Max(2, series.Count);
            var cols = Math.Max(2, categoryCount);
            double? ValueAt(int row, int col)
            {
                var s = series[Math.Min(row, series.Count - 1)];
                var c = Math.Min(col, categoryCount - 1);
                return c < s.Values.Count && s.Values[c] is { } v && double.IsFinite(v)
                    ? Math.Clamp(v, _minimum, _maximum)
                    : null;
            }

            double GridX(int col) => col / (double)(cols - 1);
            double GridY(int row) => row / (double)(rows - 1);

            var cells = new List<(double Depth, int Row, int Col)>((rows - 1) * (cols - 1));
            for (var row = 0; row < rows - 1; row++)
            {
                for (var col = 0; col < cols - 1; col++)
                {
                    var depth = Project((GridX(col) + GridX(col + 1)) / 2, (GridY(row) + GridY(row + 1)) / 2, (_minimum + _maximum) / 2).Depth;
                    cells.Add((depth, row, col));
                }
            }

            // Painter's order: farthest cell first.
            if (_threeD)
                cells.Sort((a, b) => b.Depth.CompareTo(a.Depth));

            foreach (var (_, row, col) in cells)
            {
                if (ValueAt(row, col) is not { } v00 || ValueAt(row, col + 1) is not { } v10 ||
                    ValueAt(row + 1, col + 1) is not { } v11 || ValueAt(row + 1, col) is not { } v01)
                {
                    continue;
                }

                var corners = new[]
                {
                    new Point3(GridX(col), GridY(row), v00),
                    new Point3(GridX(col + 1), GridY(row), v10),
                    new Point3(GridX(col + 1), GridY(row + 1), v11),
                    new Point3(GridX(col), GridY(row + 1), v01),
                };
                var center = new Point3(
                    (corners[0].X + corners[1].X) / 2,
                    (corners[0].Y + corners[3].Y) / 2,
                    (v00 + v10 + v11 + v01) / 4);

                if (_wireframe)
                {
                    if (_threeD)
                    {
                        AddBandedSegment(corners[0], corners[1], SurfacePrimitiveRole.BandLine);
                        AddBandedSegment(corners[0], corners[3], SurfacePrimitiveRole.BandLine);
                        if (col == cols - 2)
                            AddBandedSegment(corners[1], corners[2], SurfacePrimitiveRole.BandLine);
                        if (row == rows - 2)
                            AddBandedSegment(corners[3], corners[2], SurfacePrimitiveRole.BandLine);
                    }
                    else
                    {
                        for (var k = 0; k < 4; k++)
                            AddContourLines([corners[k], corners[(k + 1) % 4], center]);
                    }

                    continue;
                }

                var triangles = new List<(double Depth, Point3[] Points)>(4);
                for (var k = 0; k < 4; k++)
                {
                    var triangle = new[] { corners[k], corners[(k + 1) % 4], center };
                    var depth = _threeD
                        ? Project((triangle[0].X + triangle[1].X + triangle[2].X) / 3, (triangle[0].Y + triangle[1].Y + triangle[2].Y) / 3, (triangle[0].V + triangle[1].V + triangle[2].V) / 3).Depth
                        : 0;
                    triangles.Add((depth, triangle));
                }

                if (_threeD)
                    triangles.Sort((a, b) => b.Depth.CompareTo(a.Depth));
                foreach (var (_, triangle) in triangles)
                    AddBandedFill(triangle);

                if (_threeD)
                {
                    for (var k = 0; k < 4; k++)
                        AddBandedSegment(corners[k], corners[(k + 1) % 4], SurfacePrimitiveRole.MeshLine);
                }
            }
        }

        private int BandOf(double value)
        {
            for (var i = 0; i < _bands.Count; i++)
            {
                if (value < _bands[i].Upper)
                    return i;
            }

            return _bands.Count - 1;
        }

        private void AddBandedFill(Point3[] triangle)
        {
            var low = Math.Min(triangle[0].V, Math.Min(triangle[1].V, triangle[2].V));
            var high = Math.Max(triangle[0].V, Math.Max(triangle[1].V, triangle[2].V));
            for (var band = BandOf(low); band < _bands.Count; band++)
            {
                var lower = _bands[band].Lower;
                var upper = _bands[band].Upper;
                if (lower > high)
                    break;

                IReadOnlyList<Point3> piece = triangle;
                if (band > 0)
                    piece = Clip(piece, lower, keepAbove: true);
                if (band < _bands.Count - 1)
                    piece = Clip(piece, upper, keepAbove: false);
                if (piece.Count < 3)
                    continue;

                var points = new LayoutPoint[piece.Count];
                for (var i = 0; i < piece.Count; i++)
                    points[i] = Screen(piece[i].X, piece[i].Y, piece[i].V);
                _primitives.Add(new SurfacePrimitive(SurfacePrimitiveRole.BandFill, points, band));
            }
        }

        private static List<Point3> Clip(IReadOnlyList<Point3> polygon, double level, bool keepAbove)
        {
            var result = new List<Point3>(polygon.Count + 2);
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                var aIn = keepAbove ? a.V >= level : a.V <= level;
                var bIn = keepAbove ? b.V >= level : b.V <= level;
                if (aIn)
                    result.Add(a);
                if (aIn != bIn)
                {
                    var t = (level - a.V) / (b.V - a.V);
                    result.Add(new Point3(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t), level));
                }
            }

            return result;
        }

        private void AddBandedSegment(Point3 a, Point3 b, SurfacePrimitiveRole role)
        {
            var stops = new List<double> { 0 };
            if (Math.Abs(b.V - a.V) > 1e-12)
            {
                for (var i = 1; i < _bands.Count; i++)
                {
                    var t = (_bands[i].Lower - a.V) / (b.V - a.V);
                    if (t > 0 && t < 1)
                        stops.Add(t);
                }
            }

            stops.Add(1);
            stops.Sort();
            for (var i = 0; i < stops.Count - 1; i++)
            {
                var t0 = stops[i];
                var t1 = stops[i + 1];
                if (t1 - t0 < 1e-9)
                    continue;
                var mid = a.V + ((b.V - a.V) * ((t0 + t1) / 2));
                _primitives.Add(new SurfacePrimitive(role,
                    [At(a, b, t0), At(a, b, t1)],
                    BandOf(mid)));
            }
        }

        private LayoutPoint At(Point3 a, Point3 b, double t) =>
            Screen(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t), a.V + ((b.V - a.V) * t));

        // Wireframe contour: the iso-lines at each band boundary through one triangle.
        private void AddContourLines(Point3[] triangle)
        {
            for (var band = 1; band < _bands.Count; band++)
            {
                var level = _bands[band].Lower;
                var crossings = new List<LayoutPoint>(2);
                for (var i = 0; i < 3; i++)
                {
                    var a = triangle[i];
                    var b = triangle[(i + 1) % 3];
                    if ((a.V < level) == (b.V < level) || Math.Abs(b.V - a.V) < 1e-12)
                        continue;
                    crossings.Add(At(a, b, (level - a.V) / (b.V - a.V)));
                }

                if (crossings.Count == 2)
                    _primitives.Add(new SurfacePrimitive(SurfacePrimitiveRole.BandLine, crossings, band));
            }
        }

        public void AddLabels(IReadOnlyList<ChartSeriesData> series, IReadOnlyList<string> categories, int categoryCount)
        {
            var rows = Math.Max(2, series.Count);
            var cols = Math.Max(2, categoryCount);
            var categoryFont = _chart.XAxisLabelFontSize > 0 ? _chart.XAxisLabelFontSize : 9;
            var valueFont = _chart.YAxisLabelFontSize > 0 ? _chart.YAxisLabelFontSize : 9;
            string CategoryLabel(int i) => i < categories.Count && !string.IsNullOrEmpty(categories[i]) ? categories[i] : (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string SeriesLabel(int i) => series[i].Name ?? $"Series {series[i].SeriesIndex + 1}";

            if (!_threeD)
            {
                // Contour: categories under the plot, series up the left side (first series at the bottom).
                if (!_chart.HideXAxis)
                {
                    for (var c = 0; c < categoryCount; c++)
                    {
                        var x = categoryCount == 1 ? 0.5 : c / (double)(cols - 1);
                        // Dropped by about half a line so the outermost labels clear the series labels at the corners.
                        _labels.Add(new PendingLabel(CategoryLabel(c), new LayoutPoint(x, 1), 0, (LabelGap / 2) + (categoryFont * 0.7), 0.5, 0, categoryFont));
                    }
                }

                if (!_chart.HideYAxis)
                {
                    for (var s = 0; s < series.Count; s++)
                    {
                        var y = series.Count == 1 ? 0.5 : s / (double)(rows - 1);
                        _labels.Add(new PendingLabel(SeriesLabel(s), new LayoutPoint(0, 1 - y), -LabelGap, 0, 1, 0.5, valueFont));
                    }
                }

                return;
            }

            // Value axis on the left-most vertical edge of the box.
            var edges = new[] { (0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0) };
            var valueEdge = edges.MinBy(e => Screen(e.Item1, e.Item2, _minimum).X);
            if (!_chart.HideYAxis)
            {
                for (var i = 0; i <= _bands.Count; i++)
                {
                    var level = i == _bands.Count ? _bands[^1].Upper : _bands[i].Lower;
                    _labels.Add(new PendingLabel(
                        FormatValue(_chart, level),
                        Screen(valueEdge.Item1, valueEdge.Item2, level),
                        -LabelGap, 0, 1, 0.5, valueFont));
                }
            }

            // Category labels under the visible front floor edge, series labels beside the visible side edge.
            var frontY = FacingAway(0, -1, 0) < 0 ? 0.0 : 1.0;
            var sideX = FacingAway(1, 0, 0) < 0 ? 1.0 : 0.0;
            if (!_chart.HideXAxis)
            {
                for (var c = 0; c < categoryCount; c++)
                {
                    var x = categoryCount == 1 ? 0.5 : c / (double)(cols - 1);
                    // Half a line lower than the edge so the first label clears the value axis's lowest label.
                    _labels.Add(new PendingLabel(CategoryLabel(c), Screen(x, frontY, _minimum), 0, (LabelGap / 2) + (categoryFont * 0.7), 0.5, 0, categoryFont));
                }
            }

            for (var s = 0; s < series.Count; s++)
            {
                var y = series.Count == 1 ? 0.5 : s / (double)(rows - 1);
                _labels.Add(new PendingLabel(
                    SeriesLabel(s),
                    Screen(sideX, y, _minimum),
                    // Kept clear of the last category label at the shared front corner.
                    sideX > 0.5 ? LabelGap * 2 : -LabelGap * 2,
                    LabelGap / 2,
                    sideX > 0.5 ? 0 : 1,
                    0,
                    categoryFont));
            }
        }

        public SurfaceGeometry Finish(LayoutRect plot, ITextMeasurer measurer)
        {
            // The box (or contour square) corners give the raw extent; the measured labels decide how
            // much of the plot rectangle each side gives up before the raw extent is stretched to fill it.
            var corners = new List<LayoutPoint>(8);
            foreach (var x in new[] { 0.0, 1.0 })
            foreach (var y in new[] { 0.0, 1.0 })
            {
                corners.Add(Screen(x, y, _minimum));
                if (_threeD)
                    corners.Add(Screen(x, y, _maximum));
            }

            var minX = corners.Min(p => p.X);
            var maxX = corners.Max(p => p.X);
            var minY = corners.Min(p => p.Y);
            var maxY = corners.Max(p => p.Y);
            var spanX = Math.Max(1e-9, maxX - minX);
            var spanY = Math.Max(1e-9, maxY - minY);

            var sizes = _labels.Select(l => measurer.Measure(l.Text, null, l.FontSize, false, false)).ToArray();
            double left = 0, right = 0, top = 0, bottom = 0;
            for (var i = 0; i < _labels.Count; i++)
            {
                var label = _labels[i];
                var size = sizes[i];
                var fx = (label.Raw.X - minX) / spanX;
                var fy = (label.Raw.Y - minY) / spanY;
                var boxLeft = label.OffsetX - (size.Width * label.AlignX);
                var boxRight = boxLeft + size.Width;
                var boxTop = label.OffsetY - (size.Height * label.AlignY);
                var boxBottom = boxTop + size.Height;
                // Only the part of a label that sticks out past the plot edge needs a margin.
                left = Math.Max(left, -boxLeft - (fx * plot.Width * 0.8));
                right = Math.Max(right, boxRight - ((1 - fx) * plot.Width * 0.8));
                top = Math.Max(top, -boxTop - (fy * plot.Height * 0.8));
                bottom = Math.Max(bottom, boxBottom - ((1 - fy) * plot.Height * 0.8));
            }

            left = Math.Min(left + 2, plot.Width * 0.35);
            right = Math.Min(right + 2, plot.Width * 0.35);
            top = Math.Min(top + 2, plot.Height * 0.3);
            bottom = Math.Min(bottom + 2, plot.Height * 0.35);
            var innerWidth = Math.Max(1, plot.Width - left - right);
            var innerHeight = Math.Max(1, plot.Height - top - bottom);
            LayoutPoint Map(LayoutPoint p) => new(
                plot.Left + left + ((p.X - minX) / spanX * innerWidth),
                plot.Top + top + ((p.Y - minY) / spanY * innerHeight));

            var primitives = _primitives
                .Select(p => p with { Points = p.Points.Select(Map).ToArray() })
                .ToList();

            var labels = new List<ChartFreeLabel>(_labels.Count);
            var placed = new List<LayoutRect>(_labels.Count);
            for (var i = 0; i < _labels.Count; i++)
            {
                var label = _labels[i];
                var anchor = Map(label.Raw);
                var freeLabel = new ChartFreeLabel(label.Text, new LayoutPoint(anchor.X + label.OffsetX, anchor.Y + label.OffsetY), label.AlignX, label.AlignY, label.FontSize);
                var bounds = freeLabel.Bounds(sizes[i]);
                // Skip a label that would overprint one already placed (Excel thins crowded axis labels).
                const double pad = 1;
                if (placed.Any(r => r.Left - pad < bounds.Right && bounds.Left < r.Right + pad && r.Top < bounds.Bottom && bounds.Top < r.Bottom))
                    continue;
                placed.Add(bounds);
                labels.Add(freeLabel);
            }

            return new SurfaceGeometry { Bands = _bands, Primitives = primitives, Labels = labels };
        }
    }
}
