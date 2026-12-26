using FluentAssertions;
using Free.Shared.Drawing;

namespace FreeX.Core.Model.Tests;

public sealed class PolygonPresetSharedDrawingTests
{
    [Fact]
    public void PolygonSites_FollowDrawingMlConnectionListOrder()
    {
        var bounds = new LayoutRect(10, 20, 200, 100);
        var oct = PresetShapeAdjustmentMath.PolygonConnectionSites(DrawingShapeKind.Octagon, bounds,
            new Dictionary<string, double> { ["adj"] = 40000 });
        oct.Should().Equal(new LayoutPoint(210, 60), new(210, 80), new(170, 120), new(50, 120),
            new(10, 80), new(10, 60), new(50, 20), new(170, 20));
        var hex = PresetShapeAdjustmentMath.PolygonConnectionSites(DrawingShapeKind.Hexagon, bounds,
            new Dictionary<string, double> { ["adj"] = 10000, ["vf"] = 60000 });
        hex.Should().HaveCount(6);
        hex[0].Should().Be(new LayoutPoint(210, 70));
        hex[1].X.Should().Be(200);
        hex[1].Y.Should().BeApproximately(95.980762, 0.0001);
        hex[2].X.Should().Be(20);
        hex[3].Should().Be(new LayoutPoint(10, 70));
        hex[4].Y.Should().BeApproximately(44.019238, 0.0001);
        hex[5].X.Should().Be(200);
    }

    [Theory]
    [InlineData(200, 100, 40000, 40)]
    [InlineData(100, 200, 40000, 40)]
    [InlineData(200, 100, 90000, 50)]
    [InlineData(100, 200, -100, 0)]
    public void Octagon_UsesShortSideForBothCornerInsets(double width, double height, double adj, double inset)
    {
        var contour = ShapeGeometryBuilder.Build(DrawingShapeKind.Octagon, new LayoutRect(0, 0, width, height),
            new Dictionary<string, double> { ["adj"] = adj }).Contours.Single();
        contour.Start.Should().Be(new LayoutPoint(0, inset));
        contour.Segments[0].End.Should().Be(new LayoutPoint(inset, 0));
        contour.Segments[3].End.Should().Be(new LayoutPoint(width, height - inset));
    }

    [Theory]
    [InlineData(200, 100, 900000, 100)]
    [InlineData(100, 200, 900000, 50)]
    [InlineData(200, 100, -1, 0)]
    public void Hexagon_PinsHorizontalGuideAndUsesVerticalFactor(double width, double height, double adj, double inset)
    {
        var contour = ShapeGeometryBuilder.Build(DrawingShapeKind.Hexagon, new LayoutRect(0, 0, width, height),
            new Dictionary<string, double> { ["adj"] = adj, ["vf"] = 60000 }).Contours.Single();
        contour.Start.Should().Be(new LayoutPoint(0, height / 2));
        contour.Segments[0].End.X.Should().BeApproximately(inset, 0.0001);
        contour.Segments[0].End.Y.Should().BeApproximately(height / 2 - height * 0.3 * Math.Sin(Math.PI / 3), 0.0001);
    }
}
