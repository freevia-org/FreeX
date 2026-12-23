using FluentAssertions;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class PolygonPresetGeometryTests
{
    private static readonly LayoutRect Bounds = new(10, 20, 200, 100);

    [Theory]
    [InlineData(DrawingShapeKind.Hexagon, 10000, 10, 0)]
    [InlineData(DrawingShapeKind.Octagon, 40000, 40, 40)]
    public void AuthoredGuide_ControlsOutlineAndEditableHandle(
        DrawingShapeKind kind, double adjustment, double insetX, double insetY)
    {
        var shape = new SlideShape { Id = 1, Kind = SlideShapeKind.AutoShape, AutoShapeKind = kind };
        shape.PresetGeometryAdjustments["adj"] = adjustment;
        var geometry = ShapeGeometryBuilder.Build(kind, Bounds, shape.PresetGeometryAdjustments);
        var contour = geometry.Contours.Single();
        var handle = ShapeGeometryAdjustmentPlanner.Build(shape, Bounds).Handles.Single();
        handle.PositionDip.X.Should().BeApproximately(Bounds.Left + insetX, 0.0001);
        handle.PositionDip.Y.Should().Be(Bounds.Top);
        if (kind == DrawingShapeKind.Hexagon)
        {
            contour.Start.Should().Be(new LayoutPoint(Bounds.Left, Bounds.Top + 50));
            contour.Segments[0].End.X.Should().BeApproximately(Bounds.Left + insetX, 0.0001);
        }
        else
        {
            contour.Start.Y.Should().BeApproximately(Bounds.Top + insetY, 0.0001);
            contour.Segments[0].End.Should().Be(new LayoutPoint(Bounds.Left + insetX, Bounds.Top));
        }
        var mutation = ShapeGeometryAdjustmentPlanner.BuildMutationPlan(shape, Bounds, "adj", handle.PositionDip);
        mutation.Value.Should().BeApproximately(adjustment, 0.0001);
    }

    [Fact]
    public void HexagonVerticalFactorAndOctagonLimits_FollowDrawingMlGuides()
    {
        var hex = ShapeGeometryBuilder.Build(DrawingShapeKind.Hexagon, Bounds,
            new Dictionary<string, double> { ["adj"] = 900000, ["vf"] = 60000 }).Contours.Single();
        hex.Segments[0].End.X.Should().BeApproximately(110, 0.0001);
        hex.Segments[0].End.Y.Should().BeApproximately(70 - 30 * Math.Sin(Math.PI / 3), 0.0001);
        var oct = ShapeGeometryBuilder.Build(DrawingShapeKind.Octagon, Bounds,
            new Dictionary<string, double> { ["adj"] = 900000 }).Contours.Single();
        oct.Start.Y.Should().Be(70);
        oct.Segments[0].End.X.Should().Be(60);
    }
}
