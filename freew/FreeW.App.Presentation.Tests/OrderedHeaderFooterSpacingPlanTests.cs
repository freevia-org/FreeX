using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class OrderedHeaderFooterSpacingPlanTests
{
    [Theory]
    [InlineData(false, false, 10, 2, 12)]
    [InlineData(true, false, 0, 2, 2)]
    [InlineData(true, true, 0, 0, 0)]
    public void AdjacentSourceParagraphs_UseMaximumAndContextualSubtraction(
        bool previousContextual, bool currentContextual,
        double expectedAfter, double expectedBefore, double expectedGap)
    {
        var document = new TextDocument();
        var previous = ParagraphWithGap("first", 0, 10, previousContextual);
        var current = ParagraphWithGap("second", 12, 0, currentContextual);
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { previous, current });

        var first = Spacing(document, story.OrderedBlocks!, 0);
        var second = Spacing(document, story.OrderedBlocks!, 1);

        first.AfterPt.Should().Be(expectedAfter);
        second.BeforePt.Should().Be(expectedBefore);
        (first.AfterPt + second.BeforePt).Should().Be(expectedGap);
    }

    [Fact]
    public void SourceSequence_DoesNotUseBodyParagraphsAtTheSameOrdinal()
    {
        var document = new TextDocument();
        document.Blocks.Add(ParagraphWithGap("body first", 0, 100));
        document.Blocks.Add(ParagraphWithGap("body second", 6, 0));
        var story = HeaderFooter.FromOrderedBlocks(new Block[]
        {
            ParagraphWithGap("header first", 0, 10), ParagraphWithGap("header second", 12, 0),
        });

        Spacing(document, story.OrderedBlocks!, 1).BeforePt.Should().Be(2);
        Spacing(document, document.Blocks, 1).BeforePt.Should().Be(0);
        DocumentBodyParagraphLayoutPlanner.Spacing(document, 1,
            DocumentParagraphFormattingResolver.Resolve(document, (Paragraph)document.Blocks[1]))
            .BeforePt.Should().Be(0, "the original BODY overload retains its own sequence");
    }

    [Fact]
    public void PhysicalTableBoundary_PreservesBothIndependentGaps()
    {
        var document = new TextDocument();
        var story = HeaderFooter.FromOrderedBlocks(new Block[]
        {
            ParagraphWithGap("before table", 0, 10, true), Table.Create(1, 1),
            ParagraphWithGap("after table", 12, 0, true),
        });

        Spacing(document, story.OrderedBlocks!, 0).AfterPt.Should().Be(10);
        Spacing(document, story.OrderedBlocks!, 2).BeforePt.Should().Be(12);
    }

    [Fact]
    public void DifferentStyles_KeepTheOrdinaryMaximumEvenWithContextualFlags()
    {
        var document = new TextDocument();
        var previous = ParagraphWithGap("first", 0, 10, true);
        var current = ParagraphWithGap("second", 12, 0, true);
        current.StyleId = "Other";
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { previous, current });

        var first = Spacing(document, story.OrderedBlocks!, 0);
        var second = Spacing(document, story.OrderedBlocks!, 1);

        first.AfterPt.Should().Be(10);
        second.BeforePt.Should().Be(2);
        (first.AfterPt + second.BeforePt).Should().Be(12);
    }

    [Fact]
    public void InheritedStyleSpacing_LeavesSourceOwnersAndFormattingUnchanged()
    {
        var document = new TextDocument();
        var style = new DocumentStyle
        {
            Id = "Header", Name = "Header", Paragraph = Gap(12, 10, true),
        };
        document.Styles[style.Id] = style;
        var previous = new Paragraph("first") { StyleId = style.Id };
        var current = new Paragraph("second") { StyleId = style.Id };
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { previous, current });
        var blocks = story.OrderedBlocks!.ToArray();
        var paragraphs = story.Paragraphs.ToArray();
        var previousFormatting = previous.Formatting;
        var currentFormatting = current.Formatting;
        var styleFormatting = style.Paragraph;
        var previousRun = previous.Runs[0];
        var currentRun = current.Runs[0];

        var first = Spacing(document, story.OrderedBlocks!, 0);
        var second = Spacing(document, story.OrderedBlocks!, 1);

        first.Should().Be(new DocumentBodyParagraphSpacingPlan(12, 0));
        second.Should().Be(new DocumentBodyParagraphSpacingPlan(0, 10));
        story.OrderedBlocks.Should().Equal(blocks);
        story.Paragraphs.Should().Equal(paragraphs);
        story.OrderedBlocks![0].Should().BeSameAs(previous);
        story.OrderedBlocks[1].Should().BeSameAs(current);
        previous.Formatting.Should().Be(previousFormatting);
        current.Formatting.Should().Be(currentFormatting);
        document.Styles[style.Id].Should().BeSameAs(style);
        style.Paragraph.Should().Be(styleFormatting);
        previous.Runs[0].Should().BeSameAs(previousRun);
        current.Runs[0].Should().BeSameAs(currentRun);
        previousRun.Text.Should().Be("first");
        currentRun.Text.Should().Be("second");
        document.Blocks.Should().BeEmpty();
    }

    private static Paragraph ParagraphWithGap(string text, double before, double after, bool contextual = false) =>
        new(text) { StyleId = "Header", Formatting = Gap(before, after, contextual) };

    private static ParagraphFormatting Gap(double before, double after, bool contextual) => new()
    {
        SpaceBeforePt = before, SpaceBeforeIsSet = true,
        SpaceAfterPt = after, SpaceAfterIsSet = true,
        ContextualSpacing = contextual,
    };

    private static DocumentBodyParagraphSpacingPlan Spacing(
        TextDocument document, IReadOnlyList<Block> blocks, int index) =>
        DocumentBodyParagraphLayoutPlanner.Spacing(document, blocks, index,
            DocumentParagraphFormattingResolver.Resolve(document, (Paragraph)blocks[index]));
}
