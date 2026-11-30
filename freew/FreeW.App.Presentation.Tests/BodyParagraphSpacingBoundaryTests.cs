using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class BodyParagraphSpacingBoundaryTests
{
    [Theory]
    [InlineData(10, 24, false, 24)]
    [InlineData(24, 10, false, 24)]
    [InlineData(10, 24, true, 24)]
    [InlineData(0, 24, false, 24)]
    [InlineData(10, 0, false, 10)]
    public void OrdinaryAdjacentParagraphs_UseMaximumOfAfterAndBefore(double after, double before, bool sameStyle, double expected)
    {
        var document = new TextDocument();
        var previous = new Paragraph("previous") { StyleId = "Normal", Formatting = Gap(0, after) };
        var current = new Paragraph("current") { StyleId = sameStyle ? "Normal" : "Heading1", Formatting = Gap(before, 0) };
        document.Blocks.Add(previous);
        document.Blocks.Add(current);
        var previousPlan = DocumentBodyParagraphLayoutPlanner.Spacing(document, 0, previous.Formatting);
        var currentPlan = DocumentBodyParagraphLayoutPlanner.Spacing(document, 1, current.Formatting);
        (previousPlan.AfterPt + currentPlan.BeforePt).Should().Be(expected,
            "OOXML spacing requests constrain one shared boundary regardless of paragraph style");
        previous.Formatting.SpaceAfterPt.Should().Be(after);
        current.Formatting.SpaceBeforePt.Should().Be(before);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TerminalPageBreak_CreditsOnlyAfterSpaceActuallyKeptOnTheNewPage(bool split, bool emptyRunAfterBreak)
    {
        var document = new TextDocument();
        if (split) document.CompatibilityFlags.Add("splitPgBreakAndParaMark");
        var previous = new Paragraph { Formatting = Gap(0, 10), Runs = { Run.PageBreak() } };
        if (emptyRunAfterBreak) previous.Runs.Add(new Run(string.Empty));
        var current = new Paragraph("current") { Formatting = Gap(24, 0) };
        document.Blocks.Add(previous); document.Blocks.Add(current);
        DocumentBodyParagraphLayoutPlanner.Spacing(document, 1, current.Formatting).BeforePt
            .Should().Be(split ? 14 : 24,
                "after-space discarded with the old-page terminal paragraph cannot pay any of the next page's before request");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NewPageOrSectionBoundary_DoesNotCreditPreviousPageAfterSpace(bool section)
    {
        var document = new TextDocument();
        var previous = new Paragraph("previous") { Formatting = Gap(0, 10) };
        if (section) previous.SectionBreak = new Section(document.Page, SectionBreakKind.NextPage);
        var current = new Paragraph("current") { Formatting = Gap(24, 0) with { PageBreakBefore = !section } };
        document.Blocks.Add(previous); document.Blocks.Add(current);
        DocumentBodyParagraphLayoutPlanner.Spacing(document, 1, current.Formatting).BeforePt.Should().Be(24);
    }

    [Fact]
    public void TableBoundary_DoesNotConflateSeparateParagraphGaps()
    {
        var document = new TextDocument();
        document.Blocks.Add(new Paragraph("previous") { Formatting = Gap(0, 10) });
        document.Blocks.Add(new Table());
        var current = new Paragraph("current") { Formatting = Gap(24, 0) };
        document.Blocks.Add(current);
        DocumentBodyParagraphLayoutPlanner.Spacing(document, 2, current.Formatting).BeforePt.Should().Be(24);
    }

    private static ParagraphFormatting Gap(double before, double after) => new()
    {
        SpaceBeforePt = before, SpaceBeforeIsSet = true,
        SpaceAfterPt = after, SpaceAfterIsSet = true,
    };
}
