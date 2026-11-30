using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class DocumentInlineFlowBreakLayoutPlannerTests
{
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public void TerminalPageBreak_EndsOnOldPageUnlessExplicitlySplitOrFollowedByContent(
        bool split, bool followingText, bool expected)
    {
        var document = new TextDocument();
        if (split) document.CompatibilityFlags.Add("splitPgBreakAndParaMark");
        var runs = new List<InlineFlowRunInput> { new(5), new(0, IsPageBreak: true) };
        if (followingText) runs.Add(new(3));
        DocumentInlineFlowBreakLayoutPlanner.EndsParagraphBeforeTerminalPageBreak(
            document, InlineFlowBreakSegmentationPlanner.Build(runs)).Should().Be(expected);
    }

    [Fact]
    public void TerminalColumnBreak_KeepsItsSeparateExistingLinePolicy()
    {
        DocumentInlineFlowBreakLayoutPlanner.EndsParagraphBeforeTerminalPageBreak(
            new TextDocument(), InlineFlowBreakSegmentationPlanner.Build([new(2), new(0, IsColumnBreak: true)]))
            .Should().BeFalse();
    }
}
