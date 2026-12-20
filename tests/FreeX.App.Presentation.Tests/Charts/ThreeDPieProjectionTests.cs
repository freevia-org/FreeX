using FluentAssertions;
using Free.Shared.Drawing;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ThreeDPieProjectionTests
{
    [Fact]
    public void Layout_ProjectsFaceAndRetainsSliceAnglesAndLabels()
    {
        var chart = Chart(ChartType.ThreeDPie, c => { c.ShowDataLabels = true; c.ShowDataLabelValue = true; });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"], [Series(0, "Values", 1, 3)]));
        var arc = layout.Series[0].Slices[0].Arc;
        arc.VerticalScale.Should().Be(ThreeDPieProjection.VerticalScale);
        arc.Depth.Should().BeGreaterThan(0);
        arc.SweepAngleDegrees.Should().BeApproximately(90, 0.001);
        var label = layout.DataLabels.Single(label => label.PointIndex == 0);
        label.Anchor.Should().Be(arc.Project(arc.MidAngleDegrees,
            arc.OuterRadius * ChartRenderPolicyPlanner.ResolvePieLabelRadiusFraction(chart.DataLabelPosition)));
    }

    [Fact]
    public void HitShape_UsesProjectedFaceAndFrontWall()
    {
        var arc = new LayoutArc(new LayoutPoint(100, 100), 50, 0, 0, 360)
            { VerticalScale = 0.65, Depth = 10 };
        var shape = new ArcHitShape(arc);
        shape.Contains(new LayoutPoint(100, 135)).Should().BeTrue("the front wall is visible");
        shape.Contains(new LayoutPoint(100, 145)).Should().BeFalse();
        shape.Contains(new LayoutPoint(100, 60)).Should().BeFalse("the face is elliptical");
        shape.Bounds.Should().Be(new LayoutRect(50, 67.5, 100, 75));
        arc.FrontEdges().Should().Equal((90d, 270d));
    }

    [Fact]
    public void FrontEdges_SplitsWrappedSlicesAtTheVisibleHalf()
    {
        var arc = new LayoutArc(new LayoutPoint(0, 0), 20, 0, 240, 240)
            { VerticalScale = 0.65, Depth = 4 };
        arc.FrontEdges().Should().Equal((240d, 270d), (450d, 480d));
    }
}
