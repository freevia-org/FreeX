using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class LeadingContentHiddenMarkTests
{
    [Fact]
    public void HiddenSpacerWithPageBreakBefore_ClearsPreviousPageHeightAndNoteBand()
    {
        var document = new TextDocument();
        document.Footnotes[1] = new Footnote(1, "note");
        var previous = new Paragraph();
        previous.Runs.Add(new Run("1") { FootnoteId = 1 });
        document.Blocks.Add(previous);
        document.Blocks.Add(new Paragraph
        {
            MarkFormatting = RunFormatting.Default with { Hidden = true },
            Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
        });
        document.Blocks.Add(new Table());

        DocumentViewLayoutPlanner.EstimateLeadingContentHeightDip(document, 1).Should().BeGreaterThan(0);
        DocumentViewLayoutPlanner.EstimateLeadingContentHeightDip(document, 2).Should().Be(0);
        DocumentViewLayoutPlanner.EstimateLeadingContentHeightsDip(document)[2].Should().Be(0);
    }

    [Fact]
    public void HiddenMarkSpacer_DoesNotConsumeLeadingTableSpace()
    {
        var document = new TextDocument();
        var hidden = RunFormatting.Default with { Hidden = true };
        var spacer = new Paragraph { MarkFormatting = hidden };
        spacer.Runs.Add(new Run("hidden", hidden));
        document.Blocks.Add(spacer);
        document.Blocks.Add(new Table());

        DocumentViewLayoutPlanner.EstimateLeadingContentHeightDip(document, 1).Should().Be(0);
        DocumentViewLayoutPlanner.EstimateLeadingContentHeightsDip(document)[1].Should().Be(0);
    }

    [Fact]
    public void VisibleTextWithHiddenMark_StillConsumesLeadingSpace()
    {
        var document = new TextDocument();
        var paragraph = new Paragraph { MarkFormatting = RunFormatting.Default with { Hidden = true } };
        paragraph.Runs.Add(new Run("visible"));
        document.Blocks.Add(paragraph);
        document.Blocks.Add(new Table());

        DocumentViewLayoutPlanner.EstimateLeadingContentHeightDip(document, 1).Should().BeGreaterThan(0);
        DocumentViewLayoutPlanner.EstimateLeadingContentHeightsDip(document)[1].Should().BeGreaterThan(0);
    }
}
