using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class DocumentPasteFormattingTests
{
    [Fact]
    public void MergeFormatting_AdoptsDestinationTypographyButKeepsEmphasisAndLinks()
    {
        var target = new TextDocument();
        var destination = new Paragraph();
        destination.Runs.Add(new Run("abcd", RunFormatting.Default with { FontFamily = "Arial", FontSizePt = 12 }));
        target.Blocks.Add(destination);

        var source = new TextDocument();
        var first = new Paragraph();
        first.Runs.Add(new Run("linked", RunFormatting.Default with
        {
            FontFamily = "Courier New", FontSizePt = 24, Bold = true
        }) { HyperlinkUrl = "https://example.com" });
        source.Blocks.Add(first);
        var second = new Paragraph();
        second.Runs.Add(new Run("italic", RunFormatting.Default with { Italic = true }));
        source.Blocks.Add(second);

        var session = new DocumentEditingSession();
        session.LoadDocument(target);
        session.TryInsertDocumentAtBodyCaret(new DocumentTextPosition(0, 2), source,
            out _, mergeFormatting: true).Should().BeTrue();

        var paragraphs = target.Blocks.Cast<Paragraph>().ToArray();
        paragraphs.Select(p => p.PlainText).Should().Equal("ablinked", "italiccd");
        var link = paragraphs[0].Runs.Single(r => r.HyperlinkUrl is not null);
        link.HyperlinkUrl.Should().Be("https://example.com");
        link.Formatting.FontFamily.Should().Be("Arial");
        link.Formatting.FontSizePt.Should().Be(12);
        link.Formatting.Bold.Should().BeTrue();
        paragraphs[1].Runs.First().Formatting.Italic.Should().BeTrue();
        first.Runs[0].Formatting.FontSizePt.Should().Be(24);
        session.Commands.Undo().Should().BeTrue();
        target.Blocks.Single().Should().BeSameAs(destination);
    }

    [Fact]
    public void MergeFormatting_DoesNotMutateOrPartiallyInsertUnsupportedObjects()
    {
        var target = new TextDocument();
        target.Blocks.Add(new Paragraph());
        var source = new TextDocument();
        source.Blocks.Add(new Table());
        var session = new DocumentEditingSession();
        session.LoadDocument(target);
        session.TryInsertDocumentAtBodyCaret(new DocumentTextPosition(0, 0), source,
            out _, mergeFormatting: true).Should().BeFalse();
        target.Blocks.Should().ContainSingle();
    }

    [Fact]
    public void MergeFormattingPlan_RequestsRichMergeInsteadOfPlainText()
    {
        var source = new TextDocument();
        var plan = FreeWClipboardApplicationWorkflow.PlanPaste(
            new FreeWClipboardPayload("text", source), FreeW.App.Presentation.Dialogs.PasteSpecialOption.MergeFormatting);
        plan.RichDocument.Should().BeSameAs(source);
        plan.MergeRichFormatting.Should().BeTrue();
    }
}
