using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class MirrorColumnSafetyPlannerTests
{
    [Theory]
    [InlineData(1, 10, 10, 12, 100, false)]
    [InlineData(2, 20, 20, 12, 6, false)]
    [InlineData(2, 20, 20, 12, 7, true)]
    [InlineData(2, 4, 20, 30, 5, true)]
    public void OverlapUsesPhysicalMarginsAndGap(int columns, double left, double right,
        double gap, double expansion, bool expected) =>
        Assert.Equal(expected, MirrorColumnSafetyPlanner.HasOverlap(columns, left, right, gap, expansion));

    [Fact]
    public void MappingRejectsMissingReorderedAndAmbiguousListOwners()
    {
        var first = new Paragraph("one") { Formatting = new ParagraphFormatting { ListKind = ListKind.Number } };
        var second = new Paragraph("two") { Formatting = first.Formatting };
        Block[] source = [first, second];
        MirrorRenderedBlock[] rendered = [new(2, false)];
        Assert.True(MirrorColumnSafetyPlanner.IsSafeListMapping(rendered, [0, 0], source));
        Assert.False(MirrorColumnSafetyPlanner.IsSafeListMapping(rendered, [0], source));
        Assert.False(MirrorColumnSafetyPlanner.IsSafeListMapping(rendered, [0, 1], source));
        Assert.False(MirrorColumnSafetyPlanner.IsSafeListMapping([new(null, true)], [0, 0], source));
        Assert.False(MirrorColumnSafetyPlanner.IsSafeListMapping([new(1, false), new(1, false)], [1, 0], source));
    }

    [Fact]
    public void TouchingPaintSpansDoNotOverlap()
    {
        Assert.False(MirrorColumnSafetyPlanner.PaintSpansOverlap(new(0, 10), new(10, 20)));
        Assert.True(MirrorColumnSafetyPlanner.PaintSpansOverlap(new(0, 11), new(10, 20)));
    }
}
