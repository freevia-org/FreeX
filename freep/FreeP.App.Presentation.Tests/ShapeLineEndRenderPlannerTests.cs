using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class ShapeLineEndRenderPlannerTests
{
    private static readonly ShapeGeometry Line = new([
        new ShapeContour(new(10, 20), [ShapeSegment.LineTo(new(110, 20))], false, false)]);

    [Theory]
    [InlineData(ShapeLineEndKind.Triangle, true, 2)]
    [InlineData(ShapeLineEndKind.Stealth, true, 3)]
    [InlineData(ShapeLineEndKind.Diamond, true, 3)]
    [InlineData(ShapeLineEndKind.Oval, true, 4)]
    [InlineData(ShapeLineEndKind.Arrow, false, 2)]
    public void MarkerKindsProduceDistinctPaintableGeometry(ShapeLineEndKind kind, bool filled, int segments)
    {
        var outline = new ResolvedOutline.Visible(new SrgbColor(0, 0, 0), 2, OutlineDash.Solid)
        {
            EndLineEnd = new(kind, ShapeLineEndSize.Large, ShapeLineEndSize.Small)
        };
        var marker = ShapeLineEndRenderPlanner.Plan(Line, null, outline).Single();
        marker.Filled.Should().Be(filled);
        marker.Geometry.Contours.Single().Segments.Should().HaveCount(segments);
        marker.Geometry.Contours.Single().Closed.Should().Be(filled);
    }

    [Fact]
    public void BeginAndEndPointOutwardWithIndependentSizes()
    {
        var outline = new ResolvedOutline.Visible(new SrgbColor(0, 0, 0), 2, OutlineDash.Solid)
        {
            BeginLineEnd = new(ShapeLineEndKind.Triangle, ShapeLineEndSize.Small, ShapeLineEndSize.Large),
            EndLineEnd = new(ShapeLineEndKind.Triangle, ShapeLineEndSize.Large, ShapeLineEndSize.Small)
        };
        var markers = ShapeLineEndRenderPlanner.Plan(Line, null, outline);
        var first = markers[0].Geometry.Contours.Single();
        var last = markers[1].Geometry.Contours.Single();
        first.Start.Should().Be(new LayoutPoint(10, 20));
        first.Segments[0].End.Should().Be(new LayoutPoint(20, 18));
        last.Start.Should().Be(new LayoutPoint(110, 20));
        last.Segments[0].End.Should().Be(new LayoutPoint(106, 25));
    }

    [Fact]
    public void RouteAndCurveUseEndpointTangentsAndSkipDegenerateSegments()
    {
        var outline = new ResolvedOutline.Gradient(
            new ResolvedFill.Gradient([new(0, new SrgbColor(0, 0, 0), 255)], GradientKind.Linear, 0),
            2, OutlineDash.Solid)
        {
            BeginLineEnd = new(ShapeLineEndKind.Triangle),
            EndLineEnd = new(ShapeLineEndKind.Triangle)
        };
        var route = new LayoutPoint[] { new(0, 0), new(0, 0), new(0, 20), new(30, 20) };
        var routed = ShapeLineEndRenderPlanner.Plan(Line, route, outline);
        routed[0].Geometry.Contours.Single().Segments[0].End.Should().Be(new LayoutPoint(3, 6));
        routed[1].Geometry.Contours.Single().Segments[0].End.Should().Be(new LayoutPoint(24, 23));
        var curve = new ShapeGeometry([new ShapeContour(new(0, 0),
            [ShapeSegment.BezierTo(new(0, 0), new(0, 10), new(20, 10))], false, false)]);
        var curved = ShapeLineEndRenderPlanner.Plan(curve, null, outline);
        curved[0].Geometry.Contours.Single().Segments[0].End.Should().Be(new LayoutPoint(3, 6));
        curved[1].Geometry.Contours.Single().Segments[0].End.Should().Be(new LayoutPoint(14, 13));
    }

    [Fact]
    public void ClosedAndDegenerateContoursHaveNoMarkers()
    {
        var outline = new ResolvedOutline.Visible(new SrgbColor(0, 0, 0), 2, OutlineDash.Solid)
        {
            BeginLineEnd = new(ShapeLineEndKind.Triangle),
            EndLineEnd = new(ShapeLineEndKind.Triangle)
        };
        var geometry = new ShapeGeometry([
            new ShapeContour(new(0, 0), [ShapeSegment.LineTo(new(1, 1))], true, true),
            new ShapeContour(new(0, 0), [ShapeSegment.LineTo(new(0, 0))], false, false)]);
        ShapeLineEndRenderPlanner.Plan(geometry, null, outline).Should().BeEmpty();
    }

    [Fact]
    public void CustomPathsOnlyProduceMarkersForStrokedPaths()
    {
        var outline = new ResolvedOutline.Visible(new SrgbColor(0, 0, 0), 2, OutlineDash.Solid)
        {
            BeginLineEnd = new(ShapeLineEndKind.Triangle),
            EndLineEnd = new(ShapeLineEndKind.Diamond)
        };
        var hidden = new ShapeGeometry([new ShapeContour(new(200, 0),
            [ShapeSegment.LineTo(new(300, 0))], false, false)]);
        var paths = new[] { new ShapePathPaint(hidden, false, false), new ShapePathPaint(Line, false, true) };
        var markers = ShapeLineEndRenderPlanner.Plan(new ShapeGeometry(
            [.. hidden.Contours, .. Line.Contours]), null, outline, paths);
        markers.Should().HaveCount(2);
        markers[0].Geometry.Contours.Single().Start.Should().Be(new LayoutPoint(10, 20));
        markers[1].Geometry.Contours.Single().Start.Should().Be(new LayoutPoint(110, 20));
        ShapeLineEndRenderPlanner.Plan(hidden, null, outline, [paths[0]]).Should().BeEmpty();
    }
}
