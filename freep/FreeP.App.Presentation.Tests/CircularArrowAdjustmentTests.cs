using FluentAssertions;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class CircularArrowAdjustmentTests
{
    [Fact]
    public void HeadHandle_ProducesBothPolarGuides()
    {
        var bounds = new LayoutRect(10, 20, 200, 100);
        var shape = new SlideShape { Id = 1, Kind = SlideShapeKind.AutoShape, AutoShapeKind = DrawingShapeKind.CircularArrow };
        var plan = ShapeGeometryAdjustmentPlanner.Build(shape, bounds);
        plan.CanEdit.Should().BeTrue();
        plan.Handles.Select(h => h.Name).Should().Equal("adj2", "adj4", "adj1", "adj5");
        var head = plan.Handles.Single(h => h.Name == "adj1");
        var mutation = ShapeGeometryAdjustmentPlanner.BuildMutationPlan(shape, bounds, head.Name, head.PositionDip);
        mutation.ShouldApply.Should().BeTrue();
        mutation.Value.Should().BeApproximately(12500, 0.001);
        mutation.SecondaryValue.Should().BeApproximately(20457681, 0.001);
    }

    [Fact]
    public void StartHandle_TracksNonsquarePresetPosition()
    {
        var bounds = new LayoutRect(10, 20, 200, 100);
        var shape = new SlideShape { Id = 1, Kind = SlideShapeKind.AutoShape, AutoShapeKind = DrawingShapeKind.CircularArrow };
        var target = CircularArrowGeometry.GetHandles(bounds,
            new Dictionary<string, double> { ["adj4"] = 5400000 }).Single(h => h.Name == "adj4");
        var mutation = ShapeGeometryAdjustmentPlanner.BuildMutationPlan(shape, bounds, "adj4", target.Position);
        mutation.ShouldApply.Should().BeTrue();
        mutation.Value.Should().BeApproximately(5400000, 10);
    }
}
