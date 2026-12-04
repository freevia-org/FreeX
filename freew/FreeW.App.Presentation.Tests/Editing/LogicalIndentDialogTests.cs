using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class LogicalIndentDialogTests
{
    [Fact]
    public void OneDialogMapsEachParagraphsDirectionEvenWhenTheyShareTheSameRawFormatting()
    {
        var document = Create(); var shared = ParagraphFormatting.Default;
        var left = new Paragraph("left") { Formatting = shared };
        var right = new Paragraph("right") { Formatting = shared, StyleId = "Rtl" };
        document.Blocks.AddRange([left, right]); var session = new DocumentEditingSession(); session.LoadDocument(document);
        session.Paragraphs.ApplyDialogFormattingTargets(
            [ParagraphFormattingTarget.ForBody(document, 0, left), ParagraphFormattingTarget.ForBody(document, 1, right)],
            TextAlignment.Left, 42, 9, 0, 0, 0, LineSpacingRule.Multiple, 1).Should().BeTrue();
        left.Formatting.LogicalIndents!.StartPt.Should().Be(42); left.Formatting.LogicalIndents.EndPt.Should().Be(9);
        right.Formatting.LogicalIndents!.StartPt.Should().Be(9); right.Formatting.LogicalIndents.EndPt.Should().Be(42);
        ParagraphStyleCascade.Resolve(document, left).IndentLeftPt.Should().Be(42);
        ParagraphStyleCascade.Resolve(document, right).IndentLeftPt.Should().Be(42);
        session.Commands.Undo().Should().BeTrue();
        left.Formatting.Should().BeSameAs(shared); right.Formatting.Should().BeSameAs(shared);
        session.Commands.CanUndo.Should().BeFalse(); session.Commands.Redo().Should().BeTrue();
        ParagraphStyleCascade.Resolve(document, right).IndentRightPt.Should().Be(9);
    }

    [Fact]
    public void FlowOnlyDialogIntentDoesNotMaterializeInheritedLogicalIndents()
    {
        var document = Create(); var paragraph = new Paragraph("source") { StyleId = "Rtl" };
        document.Blocks.Add(paragraph); var before = paragraph.Formatting;
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        session.Paragraphs.ApplyDialogFormattingTargets([ParagraphFormattingTarget.ForBody(document, 0, paragraph)],
            36, 18, 0, 0, 8, 1.15, true, false, false, false, false, false, false,
            new ParagraphBreaksDialogIntent(ParagraphBreaksDialogEdits.KeepWithNext)).Should().BeTrue();
        paragraph.Formatting.LogicalIndents.Should().BeNull();
        paragraph.Formatting.IndentLeftIsSet.Should().BeFalse(); paragraph.Formatting.IndentRightIsSet.Should().BeFalse();
        paragraph.Formatting.KeepWithNext.Should().BeTrue();
        session.Commands.Undo().Should().BeTrue(); paragraph.Formatting.Should().BeSameAs(before);
    }

    private static TextDocument Create()
    {
        var document = new TextDocument { DefaultParagraph = ParagraphFormatting.Default with
        {
            LogicalIndents = new(18, 36), IndentLeftPt = 18, IndentRightPt = 36,
            IndentLeftIsSet = true, IndentRightIsSet = true,
        } };
        document.Styles.Add("Rtl", new DocumentStyle { Id = "Rtl", Name = "Rtl",
            Paragraph = ParagraphFormatting.Default with { Rtl = true, RtlIsSet = true } });
        return document;
    }
}
