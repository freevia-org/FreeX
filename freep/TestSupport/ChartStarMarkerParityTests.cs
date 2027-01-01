using FreeP.App.Compositor;
using FreeP.Core.Model;
using FluentAssertions;
using Xunit;

namespace FreeP.Tests;

public sealed class ChartStarMarkerParityTests
{
    [Fact]
    public void StarMarker_UsesClosedFivePointGeometryWithAuthoredStyle()
    {
        var fill = new ChartFillPlan(new SrgbColor(30, 60, 90), 200);
        var stroke = new ChartStrokePlan(new SrgbColor(90, 60, 30), 170, 1.75);
        var marker = new ChartCirclePrimitive(0, 0, new ChartPlanPoint(10, 20), 6,
            ChartMarkerPrimitiveSymbol.Star, fill, stroke);

        var path = ChartRenderCommandPlanner.PlanMarker(marker).Primitives
            .Should().ContainSingle().Which.Should().BeOfType<ChartMarkerRenderPrimitive.Path>().Subject;
        path.Stroke.Should().Be(stroke);
        path.Geometry.IsClosed.Should().BeTrue();
        path.Geometry.Fill.Should().Be(fill);
        path.Geometry.Points.Should().HaveCount(10);
        path.Geometry.Points[0].X.Should().BeApproximately(10, 0.00001);
        path.Geometry.Points[0].Y.Should().BeApproximately(14, 0.00001);
        for (int i = 0; i < 10; i++)
        {
            var point = path.Geometry.Points[i];
            double distance = Math.Sqrt(Math.Pow(point.X - 10, 2) + Math.Pow(point.Y - 20, 2));
            distance.Should().BeApproximately(i % 2 == 0 ? 6 : 6 * 0.382, 0.00001);
        }
    }
}
