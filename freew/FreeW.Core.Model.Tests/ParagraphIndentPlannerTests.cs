using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class ParagraphIndentPlannerTests
{
    [Theory]
    [InlineData(1, false, 40, 20)]
    [InlineData(2, false, 20, 40)]
    [InlineData(1, true, 40, 20)]
    public void CompatibilityExchangesAuthoredValuesOnlyForMirroredBodyParagraphs(
        int page, bool inTable, double left, double right)
    {
        var format = new ParagraphFormatting { MirrorIndents = true, IndentLeftPt = 40, IndentRightPt = 20 };
        Assert.Equal(new ParagraphIndentGeometry(left, right, 0),
            ParagraphIndentPlanner.Resolve(format, page, inTable, swapMirrorIndents: true));
        Assert.Equal(new ParagraphIndentGeometry(40, 20, 0),
            ParagraphIndentPlanner.Resolve(format with { MirrorIndents = false }, page, inTable, swapMirrorIndents: true));
    }

    [Theory]
    [InlineData(1, false, 20, 40)]
    [InlineData(2, false, 40, 20)]
    [InlineData(3, false, 20, 40)]
    [InlineData(1, true, 40, 20)]
    public void MirroredEdgesUsePhysicalPageAndIgnoreTableParagraphs(int page, bool inTable, double left, double right)
    {
        var format = new ParagraphFormatting
        {
            MirrorIndents = true, IndentLeftPt = 40, IndentRightPt = 20, FirstLineIndentPt = -8
        };
        Assert.Equal(new ParagraphIndentGeometry(left, right, -8), ParagraphIndentPlanner.Resolve(format, page, inTable));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public void DisabledOrAbsentKeepsPhysicalEdges(bool? mirror)
    {
        var format = new ParagraphFormatting { MirrorIndents = mirror, IndentLeftPt = 40, IndentRightPt = 20 };
        Assert.Equal(new ParagraphIndentGeometry(40, 20, 0), ParagraphIndentPlanner.Resolve(format, 1));
    }
}
