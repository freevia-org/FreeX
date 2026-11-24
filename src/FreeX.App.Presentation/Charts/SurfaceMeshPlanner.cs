using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Builds a deterministic oblique mesh from a rectangular surface data matrix.</summary>
public static class SurfaceMeshPlanner
{
    private readonly record struct SurfaceVertex(double SeriesAxis, double DepthAxis, double Value);

    /// <param name="values">Rows are categories/depth; columns are series along the front axis.</param>
    public static IReadOnlyList<SurfaceFacet> Build(
        IReadOnlyList<IReadOnlyList<double?>> values,
        ChartBlankDisplayMode blankDisplayMode = ChartBlankDisplayMode.Gap,
        double? axisMinimum = null,
        double? axisMaximum = null,
        Chart3DViewModel? view = null,
        double? colorBandStep = null,
        ChartModel? chart = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        var rowCount = values.Count;
        var columnCount = values.Count == 0 ? 0 : values.Max(row => row.Count);
        if (rowCount < 2 || columnCount < 2)
            return [];

        var matrix = new double?[rowCount, columnCount];
        for (var row = 0; row < rowCount; row++)
        for (var column = 0; column < values[row].Count; column++)
        {
            if (values[row][column] is { } value && double.IsFinite(value))
                matrix[row, column] = value;
        }

        if (blankDisplayMode == ChartBlankDisplayMode.Zero)
        {
            for (var row = 0; row < rowCount; row++)
            for (var column = 0; column < columnCount; column++)
                matrix[row, column] ??= 0;
        }
        else if (blankDisplayMode == ChartBlankDisplayMode.Span)
        {
            InterpolateBlanks(matrix, rowCount, columnCount);
        }

        var minimum = double.PositiveInfinity;
        var maximum = double.NegativeInfinity;
        for (var row = 0; row < rowCount; row++)
        for (var column = 0; column < columnCount; column++)
        {
            if (matrix[row, column] is not { } number)
                continue;
            minimum = Math.Min(minimum, number);
            maximum = Math.Max(maximum, number);
        }

        if (!double.IsFinite(minimum) || !double.IsFinite(maximum))
            return [];

        var projectionMinimum = axisMinimum is { } requestedMinimum && double.IsFinite(requestedMinimum)
            ? requestedMinimum
            : minimum;
        var projectionMaximum = axisMaximum is { } requestedMaximum && double.IsFinite(requestedMaximum)
            ? requestedMaximum
            : maximum;
        if (projectionMinimum >= projectionMaximum)
        {
            projectionMinimum = minimum;
            projectionMaximum = maximum;
        }

        var bands = SurfaceColorScalePlanner.BuildBands(
            projectionMinimum,
            projectionMaximum,
            colorBandStep ?? (projectionMaximum - projectionMinimum) / 8,
            chart);
        var facets = new List<SurfaceFacet>((rowCount - 1) * (columnCount - 1) * 4);
        for (var row = rowCount - 2; row >= 0; row--)
        for (var column = 0; column < columnCount - 1; column++)
        {
            if (matrix[row, column] is not { } a ||
                matrix[row, column + 1] is not { } b ||
                matrix[row + 1, column + 1] is not { } c ||
                matrix[row + 1, column] is not { } d)
                continue;

            var depthA = row / (double)(rowCount - 1);
            var depthB = (row + 1) / (double)(rowCount - 1);
            var seriesA = column / (double)(columnCount - 1);
            var seriesB = (column + 1) / (double)(columnCount - 1);
            var vertexA = new SurfaceVertex(seriesA, depthA, a);
            var vertexB = new SurfaceVertex(seriesB, depthA, b);
            var vertexC = new SurfaceVertex(seriesB, depthB, c);
            var vertexD = new SurfaceVertex(seriesA, depthB, d);

            // A bilinear quad is split along a stable diagonal, then each triangle is clipped to
            // every value band. That creates the horizontal color contours Excel draws instead of
            // assigning one average color to a whole data cell.
            AddTriangleBands(vertexA, vertexB, vertexC);
            AddTriangleBands(vertexA, vertexC, vertexD);
        }

        // In 3-D view, draw distant facets first so nearer facets cover their overlap.
        return facets.OrderBy(facet => facet.Depth).ToArray();

        void AddTriangleBands(SurfaceVertex first, SurfaceVertex second, SurfaceVertex third)
        {
            var triangle = new List<SurfaceVertex>(3) { first, second, third };
            var triangleMinimum = Math.Min(first.Value, Math.Min(second.Value, third.Value));
            var triangleMaximum = Math.Max(first.Value, Math.Max(second.Value, third.Value));
            var firstBand = SurfaceColorScalePlanner.GetBandIndex(triangleMinimum, bands);
            var lastBand = SurfaceColorScalePlanner.GetBandIndex(triangleMaximum, bands);

            for (var bandIndex = firstBand; bandIndex <= lastBand; bandIndex++)
            {
                var band = bands[bandIndex];
                var polygon = ClipToValue(ClipToValue(triangle, band.Minimum, keepGreater: true), band.Maximum, keepGreater: false);
                if (polygon.Count < 3 || Math.Abs(SignedArea(polygon)) < 1e-12)
                    continue;

                var projected = polygon.Select(Project).ToArray();
                var points = projected.Select(point => point.Point).ToArray();
                var depth = projected.Average(point => point.Depth);
                facets.Add(new SurfaceFacet(
                    points[0],
                    points[1],
                    points[2],
                    points[^1],
                    band.Color,
                    depth,
                    points,
                    bandIndex));
            }
        }

        List<SurfaceVertex> ClipToValue(IReadOnlyList<SurfaceVertex> polygon, double boundary, bool keepGreater)
        {
            if (polygon.Count == 0)
                return [];

            var output = new List<SurfaceVertex>(polygon.Count + 1);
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
                        output.Add(new SurfaceVertex(
                            previous.SeriesAxis + (current.SeriesAxis - previous.SeriesAxis) * fraction,
                            previous.DepthAxis + (current.DepthAxis - previous.DepthAxis) * fraction,
                            boundary));
                    }
                }

                if (currentInside)
                    output.Add(current);
                previous = current;
                previousInside = currentInside;
            }

            return RemoveAdjacentDuplicates(output);
        }

        (LayoutPoint Point, double Depth) Project(SurfaceVertex vertex)
        {
            var height = projectionMaximum == projectionMinimum
                ? 0.5
                : double.IsFinite(projectionMaximum - projectionMinimum)
                    ? (vertex.Value - projectionMinimum) / (projectionMaximum - projectionMinimum)
                    : (vertex.Value * 0.5 - projectionMinimum * 0.5) / (projectionMaximum * 0.5 - projectionMinimum * 0.5);
            if (!double.IsFinite(height))
                height = 0.5;

            return ProjectPoint(vertex.SeriesAxis, vertex.DepthAxis, Math.Clamp(height, 0, 1), view);
        }

        static double SignedArea(IReadOnlyList<SurfaceVertex> polygon)
        {
            var area = 0d;
            for (var index = 0; index < polygon.Count; index++)
            {
                var current = polygon[index];
                var next = polygon[(index + 1) % polygon.Count];
                area += current.SeriesAxis * next.DepthAxis - next.SeriesAxis * current.DepthAxis;
            }

            return area * 0.5;
        }

        static List<SurfaceVertex> RemoveAdjacentDuplicates(List<SurfaceVertex> polygon)
        {
            if (polygon.Count < 2)
                return polygon;

            var result = new List<SurfaceVertex>(polygon.Count);
            foreach (var vertex in polygon)
            {
                if (result.Count == 0 ||
                    Math.Abs(result[^1].SeriesAxis - vertex.SeriesAxis) > 1e-12 ||
                    Math.Abs(result[^1].DepthAxis - vertex.DepthAxis) > 1e-12 ||
                    Math.Abs(result[^1].Value - vertex.Value) > 1e-12)
                    result.Add(vertex);
            }

            if (result.Count > 1 &&
                Math.Abs(result[0].SeriesAxis - result[^1].SeriesAxis) <= 1e-12 &&
                Math.Abs(result[0].DepthAxis - result[^1].DepthAxis) <= 1e-12 &&
                Math.Abs(result[0].Value - result[^1].Value) <= 1e-12)
                result.RemoveAt(result.Count - 1);

            return result;
        }

    }

    /// <summary>Builds the unfilled grid edges used by Excel's wireframe 3-D surface subtype.</summary>
    public static IReadOnlyList<SurfaceLineSegment> BuildWireframeLines(
        IReadOnlyList<IReadOnlyList<double?>> values,
        ChartBlankDisplayMode blankDisplayMode,
        double? axisMinimum,
        double? axisMaximum,
        Chart3DViewModel? view = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        var rowCount = values.Count;
        var columnCount = rowCount == 0 ? 0 : values.Max(row => row.Count);
        if (rowCount < 2 || columnCount < 2)
            return [];

        var matrix = new double?[rowCount, columnCount];
        for (var row = 0; row < rowCount; row++)
        for (var column = 0; column < values[row].Count; column++)
        {
            if (values[row][column] is { } value && double.IsFinite(value))
                matrix[row, column] = value;
        }

        if (blankDisplayMode == ChartBlankDisplayMode.Zero)
        {
            for (var row = 0; row < rowCount; row++)
            for (var column = 0; column < columnCount; column++)
                matrix[row, column] ??= 0;
        }
        else if (blankDisplayMode == ChartBlankDisplayMode.Span)
        {
            InterpolateBlanks(matrix, rowCount, columnCount);
        }

        var minimum = double.PositiveInfinity;
        var maximum = double.NegativeInfinity;
        for (var row = 0; row < rowCount; row++)
        for (var column = 0; column < columnCount; column++)
        {
            if (matrix[row, column] is not { } value)
                continue;
            minimum = Math.Min(minimum, value);
            maximum = Math.Max(maximum, value);
        }
        if (!double.IsFinite(minimum) || !double.IsFinite(maximum))
            return [];

        var projectionMinimum = axisMinimum is { } requestedMinimum && double.IsFinite(requestedMinimum)
            ? requestedMinimum
            : minimum;
        var projectionMaximum = axisMaximum is { } requestedMaximum && double.IsFinite(requestedMaximum)
            ? requestedMaximum
            : maximum;
        if (projectionMinimum >= projectionMaximum)
        {
            projectionMinimum = minimum;
            projectionMaximum = maximum;
        }

        var lines = new List<SurfaceLineSegment>(rowCount * (columnCount - 1) + (rowCount - 1) * columnCount);
        for (var row = rowCount - 1; row >= 0; row--)
        for (var column = 0; column < columnCount; column++)
        {
            if (matrix[row, column] is not { } current)
                continue;

            var point = ProjectValue(row, column, current);
            if (column + 1 < columnCount && matrix[row, column + 1] is { } nextSeries)
                lines.Add(new SurfaceLineSegment(point, ProjectValue(row, column + 1, nextSeries)));
            if (row + 1 < rowCount && matrix[row + 1, column] is { } nextDepth)
                lines.Add(new SurfaceLineSegment(point, ProjectValue(row + 1, column, nextDepth)));
        }
        return lines;

        LayoutPoint ProjectValue(int row, int column, double value)
        {
            var height = projectionMaximum == projectionMinimum
                ? 0.5
                : double.IsFinite(projectionMaximum - projectionMinimum)
                    ? (value - projectionMinimum) / (projectionMaximum - projectionMinimum)
                    : (value * 0.5 - projectionMinimum * 0.5) / (projectionMaximum * 0.5 - projectionMinimum * 0.5);
            if (!double.IsFinite(height))
                height = 0.5;
            return ProjectNormalized(
                column / (double)(columnCount - 1),
                row / (double)(rowCount - 1),
                Math.Clamp(height, 0, 1),
                view);
        }
    }

    /// <summary>Projects a normalized point: category is depth, series is the front horizontal axis.</summary>
    public static LayoutPoint ProjectNormalized(double seriesAxis, double depth, double height, Chart3DViewModel? view = null) =>
        ProjectPoint(Math.Clamp(seriesAxis, 0, 1), Math.Clamp(depth, 0, 1), Math.Clamp(height, 0, 1), view).Point;

    public static IReadOnlyList<SurfaceLineSegment> BuildCategoryGridLines(int categoryCount, ChartModel chart)
    {
        if (!chart.ShowXAxisMajorGridlines || categoryCount <= 0)
            return [];

        var lines = new SurfaceLineSegment[categoryCount];
        for (var categoryIndex = 0; categoryIndex < categoryCount; categoryIndex++)
        {
            var category = categoryCount > 1 ? categoryIndex / (double)(categoryCount - 1) : 0.5;
            lines[categoryIndex] = new SurfaceLineSegment(
                ProjectNormalized(0, category, 0, chart.ThreeDView),
                ProjectNormalized(1, category, 0, chart.ThreeDView));
        }
        return lines;
    }

    public static IReadOnlyList<SurfaceLineSegment> BuildValueGridLines(IReadOnlyList<double> tickHeights, ChartModel chart)
    {
        if (!chart.ShowYAxisMajorGridlines)
            return [];

        var lines = new List<SurfaceLineSegment>(Math.Max(0, tickHeights.Count - 2) * 2);
        for (var tickIndex = 0; tickIndex < tickHeights.Count; tickIndex++)
        {
            var height = tickHeights[tickIndex];
            if (!double.IsFinite(height) || height <= 0 || height >= 1)
                continue;
            lines.Add(new SurfaceLineSegment(
                ProjectNormalized(0, 0, height, chart.ThreeDView),
                ProjectNormalized(0, 1, height, chart.ThreeDView)));
            lines.Add(new SurfaceLineSegment(
                ProjectNormalized(0, 1, height, chart.ThreeDView),
                ProjectNormalized(1, 1, height, chart.ThreeDView)));
        }
        return lines;
    }

    /// <summary>Builds a shared value scale for the projected 3-D value axis and its labels.</summary>
    public static AxisScale BuildValueAxisScale(double dataMinimum, double dataMaximum, ChartModel chart) =>
        AxisScale.CreateValueAxis(
            dataMinimum,
            dataMaximum,
            new PlotRect(0, 0, 400, 300),
            AxisSide.Left,
            chart.YAxisMinimum,
            chart.YAxisMaximum,
            chart.YAxisMajorUnit,
            targetTickCount: 5,
            reverseOrder: chart.YAxisReverseOrder,
            includeZeroBaseline: false,
            exactDataRange: true);

    private static void InterpolateBlanks(double?[,] data, int rows, int columns)
    {
        for (var row = 0; row < rows; row++)
            InterpolateLine(columns, column => data[row, column], (column, value) => data[row, column] = value);
        for (var column = 0; column < columns; column++)
            InterpolateLine(rows, row => data[row, column], (row, value) => data[row, column] = value);
    }

    private static void InterpolateLine(int count, Func<int, double?> read, Action<int, double> write)
    {
        var left = 0;
        while (left < count - 1)
        {
            while (left < count && read(left) is null)
                left++;
            if (left >= count - 1)
                break;

            var right = left + 1;
            while (right < count && read(right) is null)
                right++;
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

    public static IReadOnlyList<SurfaceLineSegment> BuildAxisFrame(Chart3DViewModel? view)
    {
        var lines = new List<SurfaceLineSegment>(12);
        for (var depth = 0; depth <= 1; depth++)
        for (var height = 0; height <= 1; height++)
            lines.Add(new SurfaceLineSegment(ProjectNormalized(0, depth, height, view), ProjectNormalized(1, depth, height, view)));
        for (var seriesAxis = 0; seriesAxis <= 1; seriesAxis++)
        for (var height = 0; height <= 1; height++)
            lines.Add(new SurfaceLineSegment(ProjectNormalized(seriesAxis, 0, height, view), ProjectNormalized(seriesAxis, 1, height, view)));
        for (var seriesAxis = 0; seriesAxis <= 1; seriesAxis++)
        for (var depth = 0; depth <= 1; depth++)
            lines.Add(new SurfaceLineSegment(ProjectNormalized(seriesAxis, depth, 0, view), ProjectNormalized(seriesAxis, depth, 1, view)));
        return lines;
    }

    public static IReadOnlyList<SurfaceWall> BuildWalls(Chart3DViewModel? view) =>
    [
        new SurfaceWall(
            SurfaceWallKind.Floor,
            ProjectNormalized(0, 0, 0, view),
            ProjectNormalized(1, 0, 0, view),
            ProjectNormalized(1, 1, 0, view),
            ProjectNormalized(0, 1, 0, view)),
        new SurfaceWall(
            SurfaceWallKind.Side,
            ProjectNormalized(0, 0, 0, view),
            ProjectNormalized(0, 1, 0, view),
            ProjectNormalized(0, 1, 1, view),
            ProjectNormalized(0, 0, 1, view)),
        new SurfaceWall(
            SurfaceWallKind.Back,
            ProjectNormalized(0, 1, 0, view),
            ProjectNormalized(1, 1, 0, view),
            ProjectNormalized(1, 1, 1, view),
            ProjectNormalized(0, 1, 1, view)),
    ];

    /// <summary>Returns a point outside the projected depth edge for an Excel category-axis label.</summary>
    public static LayoutPoint ProjectCategoryAxisLabel(double category, Chart3DViewModel? view = null)
    {
        var axisStart = ProjectPoint(0, 0, 0, view).Point;
        var axisEnd = ProjectPoint(0, 1, 0, view).Point;
        var seriesEnd = ProjectPoint(1, 0, 0, view).Point;
        var center = ProjectPoint(0, category, 0, view).Point;
        return OffsetOutsideAxis(center, axisStart, axisEnd, axisStart.X - seriesEnd.X, axisStart.Y - seriesEnd.Y);
    }

    /// <summary>Returns a point outside the projected front edge for an Excel series-axis label.</summary>
    public static LayoutPoint ProjectSeriesAxisLabel(double series, Chart3DViewModel? view = null)
    {
        var axisStart = ProjectPoint(0, 0, 0, view).Point;
        var axisEnd = ProjectPoint(1, 0, 0, view).Point;
        var depthEnd = ProjectPoint(0, 1, 0, view).Point;
        var center = ProjectPoint(series, 0, 0, view).Point;
        return OffsetOutsideAxis(center, axisStart, axisEnd, axisStart.X - depthEnd.X, axisStart.Y - depthEnd.Y);
    }

    /// <summary>Returns a point offset outside the projected value edge for a value-axis label.</summary>
    public static LayoutPoint ProjectValueAxisLabel(double height, Chart3DViewModel? view = null)
    {
        var axisStart = ProjectPoint(0, 0, 0, view).Point;
        var axisEnd = ProjectPoint(0, 0, 1, view).Point;
        var seriesEnd = ProjectPoint(1, 0, 0, view).Point;
        var depthEnd = ProjectPoint(0, 1, 0, view).Point;
        var center = ProjectPoint(0, 0, height, view).Point;
        return OffsetOutsideAxis(
            center,
            axisStart,
            axisEnd,
            2 * axisStart.X - seriesEnd.X - depthEnd.X,
            2 * axisStart.Y - seriesEnd.Y - depthEnd.Y);
    }

    private static LayoutPoint OffsetOutsideAxis(LayoutPoint center, LayoutPoint axisStart, LayoutPoint axisEnd, double awayX, double awayY)
    {
        var edgeX = axisEnd.X - axisStart.X;
        var edgeY = axisEnd.Y - axisStart.Y;
        var length = Math.Sqrt(edgeX * edgeX + edgeY * edgeY);
        if (!double.IsFinite(length) || length < 1e-6)
            return center;

        var normalX = edgeY / length;
        var normalY = -edgeX / length;
        if (normalX * awayX + normalY * awayY < 0)
        {
            normalX = -normalX;
            normalY = -normalY;
        }

        const double labelOffset = 0.045;
        return new LayoutPoint(center.X + normalX * labelOffset, center.Y + normalY * labelOffset);
    }

    private static (LayoutPoint Point, double Depth) ProjectPoint(double seriesAxis, double depth, double height, Chart3DViewModel? view)
    {

            var rotationX = (view?.RotationX ?? 15) * Math.PI / 180;
            var rotationY = (view?.RotationY ?? 20) * Math.PI / 180;
            var heightScale = Math.Clamp(view?.HeightPercent ?? 100, 5, 500) / 100.0;
            var depthScale = Math.Clamp(view?.DepthPercent ?? 100, 20, 2000) / 100.0;
            var x = seriesAxis - 0.5;
            var y = (depth - 0.5) * 0.6 * depthScale;
            var z = (height - 0.5) * 0.8 * heightScale;

            // rotY turns the category/depth plane; rotX raises or lowers the far side.
            var rotatedX = x * Math.Cos(rotationY) + y * Math.Sin(rotationY);
            var rotatedDepth = -x * Math.Sin(rotationY) + y * Math.Cos(rotationY);
            // Positive depth recedes from the viewer and rises on the default Excel 3-D view.
            var screenY = z * Math.Cos(rotationX) + rotatedDepth * Math.Sin(rotationX);
            var cameraDepth = z * Math.Sin(rotationX) + rotatedDepth * Math.Cos(rotationX);

            var perspective = view?.RightAngleAxes == true
                ? 0
                : Math.Clamp(view?.Perspective ?? 0, 0, 240) / 240.0 * 0.35;
            var perspectiveScale = perspective == 0 ? 1 : 1 / Math.Max(0.55, 1 - cameraDepth * perspective);
            rotatedX *= perspectiveScale;
            screenY *= perspectiveScale;

            var xExtent = 0.5 + 0.3 * depthScale;
            var yExtent = 0.4 * heightScale + 0.3 * depthScale + 0.5 * Math.Abs(Math.Sin(rotationX));
            var normalizedX = 0.04 + 0.92 * (rotatedX + xExtent) / (2 * xExtent);
            var normalizedY = 0.04 + 0.92 * (yExtent - screenY) / (2 * yExtent);
            return (new LayoutPoint(
                Math.Clamp(normalizedX, 0, 1),
                Math.Clamp(normalizedY, 0, 1)), cameraDepth);
    }
}
