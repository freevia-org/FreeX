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
    public void MergeFormatting_PreservesNestedTablesPicturesAndNoteOwnership()
    {
        var target = new TextDocument();
        var destination = new Paragraph();
        destination.Runs.Add(new Run("target", RunFormatting.Default with { FontFamily = "Arial", FontSizePt = 12 }));
        target.Blocks.Add(destination);
        target.Footnotes[1] = new Footnote(1, "Existing");
        var source = new TextDocument();
        source.Footnotes[1] = new Footnote(1, "Imported");
        var outer = new Table();
        var row = new TableRow();
        var cell = new TableCell();
        var nested = new Table();
        var nestedRow = new TableRow();
        var nestedCell = new TableCell();
        var text = new Paragraph();
        text.Runs.Add(new Run("emphasis", RunFormatting.Default with { Bold = true, FontSizePt = 24 }));
        text.Runs.Add(new Run("1") { FootnoteId = 1 });
        text.Runs.Add(new Run("") { Image = new InlineImage([1, 2, 3], 40, 20) });
        var ruby = new RubyAnnotation { PhoneticSizeHalfPoints = 12 };
        ruby.BaseFragments.Add(new RubyTextFragment("base", RunFormatting.Default with { Italic = true }));
        ruby.PhoneticFragments.Add(new RubyTextFragment("guide", RunFormatting.Default));
        text.Runs.Add(Run.FromRuby(ruby));
        nestedCell.Paragraphs.Add(text);
        nestedRow.Cells.Add(nestedCell);
        nested.Rows.Add(nestedRow);
        cell.NestedTables.Add(nested);
        row.Cells.Add(cell);
        outer.Rows.Add(row);
        source.Blocks.Add(outer);

        var session = new DocumentEditingSession();
        session.LoadDocument(target);
        session.TryInsertDocumentAtBodyCaret(new DocumentTextPosition(0, 3), source,
            out _, mergeFormatting: true).Should().BeTrue();
        var imported = target.Blocks.OfType<Table>().Single().Rows[0].Cells[0]
            .NestedTables[0].Rows[0].Cells[0].Paragraphs[0];
        imported.Runs[0].Formatting.FontFamily.Should().Be("Arial");
        imported.Runs[0].Formatting.FontSizePt.Should().Be(12);
        imported.Runs[0].Formatting.Bold.Should().BeTrue();
        imported.Runs[2].Image.Should().NotBeNull().And.NotBeSameAs(text.Runs[2].Image);
        imported.Runs[3].Ruby!.BaseFragments[0].Formatting.Italic.Should().BeTrue();
        imported.Runs[3].Ruby!.PhoneticFragments[0].Formatting.FontFamily.Should().Be("Arial");
        imported.Runs[3].Ruby!.PhoneticSizeHalfPoints.Should().Be(12);
        var noteId = imported.Runs[1].FootnoteId!.Value;
        noteId.Should().NotBe(1);
        target.Footnotes[noteId].PlainText.Should().Be("Imported");
        text.Runs[0].Formatting.FontSizePt.Should().Be(24);
        text.Runs[1].FootnoteId.Should().Be(1);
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
