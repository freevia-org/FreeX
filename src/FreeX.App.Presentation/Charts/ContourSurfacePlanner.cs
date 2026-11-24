using FreeX.Core.Model;
using System.Globalization;
namespace FreeX.App.Presentation.Charts;

/// <summary>Builds the colored contour bands and isolines used by Excel-style 2-D surface charts.</summary>
public static class ContourSurfacePlanner
{
    private readonly record struct Vertex(double X, double Y, double Value);

    public static (IReadOnlyList<SurfaceFacet> Bands, IReadOnlyList<SurfaceLineSegment> Lines) Build(
        IReadOnlyList<IReadOnlyList<double?>> values,
        ChartModel chart)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(chart);
        var rows = values.Count;
        var columns = values.Count == 0 ? 0 : values.Max(row => row.Count);
        if (rows < 2 || columns < 2)
            return ([], []);

        var finite = values.SelectMany(row => row).Where(value => value is { } number && double.IsFinite(number))
            .Select(value => value!.Value).ToArray();
        if (finite.Length == 0)
            return ([], []);
        var minimum = finite.Min();
        var maximum = finite.Max();
        var matrix = new double?[rows, columns];
        for (var row = 0; row < rows; row++)
        for (var column = 0; column < values[row].Count; column++)
            if (values[row][column] is { } value && double.IsFinite(value))
                matrix[row, column] = value;
        if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero)
        {
            for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
                matrix[row, column] ??= 0;
            minimum = Math.Min(minimum, 0);
            maximum = Math.Max(maximum, 0);
        }
        else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Span)
        {
            InterpolateBlanks(matrix, rows, columns);
        }
        var valueScale = SurfaceMeshPlanner.BuildValueAxisScale(minimum, maximum, chart);
        var bands = SurfaceColorScalePlanner.BuildBands(valueScale, chart);
        var facets = new List<SurfaceFacet>();
        var lines = new List<SurfaceLineSegment>();
        var uniqueLines = new HashSet<string>(StringComparer.Ordinal);

        Vertex? At(int row, int column)
        {
            if (matrix[row, column] is not { } value)
                return null;
            return new Vertex(column / (double)(columns - 1), row / (double)(rows - 1), value);
        }

        for (var row = 0; row < rows - 1; row++)
        for (var column = 0; column < columns - 1; column++)
        {
            var a = At(row, column);
            var b = At(row, column + 1);
            var c = At(row + 1, column + 1);
            var d = At(row + 1, column);
            if (a is null || b is null || c is null || d is null)
                continue;
            AddTriangle(a.Value, b.Value, c.Value);
            AddTriangle(a.Value, c.Value, d.Value);
        }

        return (facets, lines);

        void AddTriangle(Vertex a, Vertex b, Vertex c)
        {
            var triangle = new List<Vertex>(3) { a, b, c };
            var triangleMinimum = Math.Min(a.Value, Math.Min(b.Value, c.Value));
            var triangleMaximum = Math.Max(a.Value, Math.Max(b.Value, c.Value));
            if (chart.Type != ChartType.SurfaceWireframe)
            {
                var firstBand = SurfaceColorScalePlanner.GetBandIndex(triangleMinimum, bands);
                var lastBand = SurfaceColorScalePlanner.GetBandIndex(triangleMaximum, bands);
                for (var bandIndex = firstBand; bandIndex <= lastBand; bandIndex++)
                {
                    var band = bands[bandIndex];
                    var polygon = Clip(Clip(triangle, band.Minimum, keepGreater: true), band.Maximum, keepGreater: false);
                    if (polygon.Count < 3 || Math.Abs(SignedArea(polygon)) < 1e-12)
                        continue;
                    var points = polygon.Select(vertex => new LayoutPoint(vertex.X, vertex.Y)).ToArray();
                    facets.Add(new SurfaceFacet(points[0], points[1], points[2], points[^1], band.Color,
                        ClippedPolygon: points, ColorBandIndex: bandIndex));
                }
            }

            if (chart.Type != ChartType.SurfaceWireframe)
                return;

            for (var bandIndex = 0; bandIndex < bands.Count - 1; bandIndex++)
            {
                var threshold = bands[bandIndex].Maximum;
                var intersections = new List<LayoutPoint>(2);
                Cross(a, b, threshold, intersections);
                Cross(b, c, threshold, intersections);
                Cross(c, a, threshold, intersections);
                if (intersections.Count != 2 || DistanceSquared(intersections[0], intersections[1]) <= 1e-12)
                    continue;

                var key = SegmentKey(intersections[0], intersections[1]);
                if (uniqueLines.Add(key))
                    lines.Add(new SurfaceLineSegment(intersections[0], intersections[1], bandIndex));
            }
        }

        static List<Vertex> Clip(IReadOnlyList<Vertex> polygon, double boundary, bool keepGreater)
        {
            if (polygon.Count == 0)
                return [];
            var output = new List<Vertex>(polygon.Count + 1);
            var previous = polygon[^1];
            var previousInside = keepGreater ? previous.Value >= boundary : previous.Value <= boundary;
            foreach (var current in polygon)
            {
                var currentInside = keepGreater ? current.Value >= boundary : current.Value <= boundary;
                if (currentInside != previousInside)
                {
                    var denominator = current.Value - previous.Value;
                    if (denominator != 0)
                    {
                        var fraction = Math.Clamp((boundary - previous.Value) / denominator, 0, 1);
                        output.Add(new Vertex(
                            previous.X + (current.X - previous.X) * fraction,
                            previous.Y + (current.Y - previous.Y) * fraction,
                            boundary));
                    }
                }
                if (currentInside)
                    output.Add(current);
                previous = current;
                previousInside = currentInside;
            }
            return output;
        }

        static double SignedArea(IReadOnlyList<Vertex> polygon)
        {
            var area = 0d;
            for (var index = 0; index < polygon.Count; index++)
            {
                var next = (index + 1) % polygon.Count;
                area += polygon[index].X * polygon[next].Y - polygon[next].X * polygon[index].Y;
            }
            return area / 2;
        }

        static void Cross(Vertex left, Vertex right, double threshold, List<LayoutPoint> result)
        {
            if ((left.Value < threshold && right.Value >= threshold) || (right.Value < threshold && left.Value >= threshold))
            {
                var fraction = (threshold - left.Value) / (right.Value - left.Value);
                result.Add(new LayoutPoint(left.X + (right.X - left.X) * fraction, left.Y + (right.Y - left.Y) * fraction));
            }
        }

        static double DistanceSquared(LayoutPoint first, LayoutPoint second)
        {
            var dx = first.X - second.X;
            var dy = first.Y - second.Y;
            return dx * dx + dy * dy;
        }

        static string SegmentKey(LayoutPoint first, LayoutPoint second)
        {
            static string PointKey(LayoutPoint point) =>
                $"{Math.Round(point.X, 10).ToString("R", CultureInfo.InvariantCulture)},{Math.Round(point.Y, 10).ToString("R", CultureInfo.InvariantCulture)}";
            var firstKey = PointKey(first);
            var secondKey = PointKey(second);
            return string.CompareOrdinal(firstKey, secondKey) <= 0 ? $"{firstKey}|{secondKey}" : $"{secondKey}|{firstKey}";
        }

        static void InterpolateBlanks(double?[,] data, int rowCount, int columnCount)
        {
            for (var row = 0; row < rowCount; row++)
                InterpolateLine(columnCount, column => data[row, column], (column, value) => data[row, column] = value);
            for (var column = 0; column < columnCount; column++)
                InterpolateLine(rowCount, row => data[row, column], (row, value) => data[row, column] = value);
        }

        static void InterpolateLine(int count, Func<int, double?> read, Action<int, double> write)
        {
            for (var left = 0; left < count - 1;)
            {
                while (left < count && read(left) is null) left++;
                if (left >= count - 1) break;
                var right = left + 1;
                while (right < count && read(right) is null) right++;
                if (right < count)
                {
                    var start = read(left)!.Value;
                    var end = read(right)!.Value;
                    for (var index = left + 1; index < right; index++)
                    {
                        var fraction = (index - left) / (double)(right - left);
                        write(index, start + (end - start) * fraction);
                    }
                }
                left = right;
            }
        }
    }
}
