using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class PositionalTabLayoutPlannerTests
{
    [Theory]
    [InlineData(PositionalTabAlignment.Left, PositionalTabRelativeTo.Margin, 0, 0)]
    [InlineData(PositionalTabAlignment.Center, PositionalTabRelativeTo.Margin, 312, 292)]
    [InlineData(PositionalTabAlignment.Right, PositionalTabRelativeTo.Margin, 624, 584)]
    [InlineData(PositionalTabAlignment.Left, PositionalTabRelativeTo.Indent, 48, 48)]
    [InlineData(PositionalTabAlignment.Center, PositionalTabRelativeTo.Indent, 288, 268)]
    [InlineData(PositionalTabAlignment.Right, PositionalTabRelativeTo.Indent, 528, 488)]
    public void PlacesFollowingTextAtReferenceEdge(PositionalTabAlignment alignment,
        PositionalTabRelativeTo reference, double anchor, double start)
    {
        var plan = PositionalTabLayoutPlanner.Build(new(alignment, reference, TabLeader.Dots),
            0, 40, 624, 48, 96);
        Assert.Equal(anchor, plan.AnchorDip);
        Assert.Equal(start, plan.SegmentStartDip);
        Assert.Equal(start, plan.AdvanceDip);
        Assert.Equal(TabLeader.Dots, plan.Leader);
        Assert.False(plan.RequiresNextLine);
    }

    [Fact]
    public void PassedAnchorRequestsNextLineWithoutMovingBackwards()
    {
        var plan = PositionalTabLayoutPlanner.Build(
            new(PositionalTabAlignment.Center, PositionalTabRelativeTo.Margin), 330, 40, 624, 48, 96);
        Assert.True(plan.RequiresNextLine);
        Assert.Equal(330, plan.SegmentStartDip);
        Assert.Equal(0, plan.AdvanceDip);
    }
}
