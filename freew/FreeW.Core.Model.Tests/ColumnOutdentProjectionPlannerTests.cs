using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class ColumnOutdentProjectionPlannerTests
{
    [Fact]
    public void FullGapIsAvailableWithoutChangingNominalColumnsOrLayout()
    {
        var left = ColumnOutdentProjectionPlanner.Project(600, 40, 160, new(0, -24, 0));
        var right = ColumnOutdentProjectionPlanner.Project(600, 236, 160, new(0, 0, 0));
        Assert.Equal(new HorizontalSpan(40, 200), left.Column);
        Assert.Equal(new HorizontalSpan(236, 396), right.Column);
        Assert.Equal(new HorizontalSpan(40, 224), left.Layout);
        Assert.Equal(new HorizontalSpan(40, 224), left.PaintClip);
        var clips = ColumnOutdentProjectionPlanner.ResolveAdjacentPaintClips(left, right);
        Assert.False(clips.HadOverlap);
        Assert.Equal(left.PaintClip, clips.Left);
        Assert.Equal(right.PaintClip, clips.Right);
    }

    [Fact]
    public void OverlapSplitsPaintOnlyAndLeavesWrappingCoordinatesIntact()
    {
        var left = ColumnOutdentProjectionPlanner.Project(600, 40, 160, new(0, -24, 0));
        var right = ColumnOutdentProjectionPlanner.Project(600, 236, 160, new(-20, 0, 0));
        var clips = ColumnOutdentProjectionPlanner.ResolveAdjacentPaintClips(left, right);
        Assert.True(clips.HadOverlap);
        Assert.Equal(new HorizontalSpan(40, 218), clips.Left);
        Assert.Equal(new HorizontalSpan(218, 396), clips.Right);
        Assert.Equal(new HorizontalSpan(40, 224), left.Layout);
        Assert.Equal(new HorizontalSpan(216, 396), right.Layout);
    }

    [Fact]
    public void CollisionBeyondNominalGapDoesNotCutIntoNeighborBeforeItsPaintStarts()
    {
        var left = ColumnOutdentProjectionPlanner.Project(600, 40, 160, new(0, -60, 0));
        var right = ColumnOutdentProjectionPlanner.Project(600, 236, 160, new(0, 0, 0));
        var clips = ColumnOutdentProjectionPlanner.ResolveAdjacentPaintClips(left, right);
        Assert.True(clips.HadOverlap);
        Assert.Equal(236, clips.Left.RightPt);
        Assert.Equal(236, clips.Right.LeftPt);
    }

    [Fact]
    public void PageClipIncludesHangingFirstLineWithoutChangingLayout()
    {
        var projection = ColumnOutdentProjectionPlanner.Project(300, 10, 270, new(-5, -40, -20));
        Assert.Equal(new HorizontalSpan(5, 320), projection.Layout);
        Assert.Equal(-15, projection.FirstLineStartPt);
        Assert.Equal(new HorizontalSpan(0, 300), projection.PaintClip);
    }

    [Fact]
    public void RtlHangingFirstLineExtendsTheRightPaintEdge()
    {
        var projection = ColumnOutdentProjectionPlanner.Project(300, 100, 160, new(5, 10, -20), rightToLeft: true);
        Assert.Equal(new HorizontalSpan(105, 250), projection.Layout);
        Assert.Equal(270, projection.FirstLineStartPt);
        Assert.Equal(new HorizontalSpan(105, 270), projection.PaintClip);
    }

    [Theory]
    [InlineData(1, false, 40, -12)]
    [InlineData(2, false, -12, 40)]
    [InlineData(1, true, -12, 40)]
    public void ResolvedMirrorEdgesRemainIndependentOfColumnPosition(int page, bool swap, double left, double right)
    {
        var format = new ParagraphFormatting { MirrorIndents = true, IndentLeftPt = -12, IndentRightPt = 40 };
        var edges = ParagraphIndentPlanner.Resolve(format, page, swapMirrorIndents: swap);
        var projection = ColumnOutdentProjectionPlanner.Project(600, 236, 160, edges);
        Assert.Equal(new HorizontalSpan(236 + left, 396 - right), projection.Layout);
        Assert.Equal(new HorizontalSpan(236, 396), projection.Column);
    }

    [Fact]
    public void RejectsInvalidGeometryAndUnorderedColumns()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ColumnOutdentProjectionPlanner.Project(0, 0, 10, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColumnOutdentProjectionPlanner.Project(100, 90, 20, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColumnOutdentProjectionPlanner.Project(100, 0, 20, new(double.NaN, 0, 0)));
        var first = ColumnOutdentProjectionPlanner.Project(100, 10, 30, default);
        var second = ColumnOutdentProjectionPlanner.Project(100, 30, 30, default);
        Assert.Throws<ArgumentException>(() => ColumnOutdentProjectionPlanner.ResolveAdjacentPaintClips(first, second));
    }
}
