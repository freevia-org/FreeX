using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewHeaderFooterRichPasteTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rich_paste_in_layout_table_stays_in_the_active_cell(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var table = Table.Create(1, 3);
            table.Rows[0].Cells[0] = new TableCell("Left");
            table.Rows[0].Cells[1] = new TableCell("AlphaOmega");
            table.Rows[0].Cells[2] = new TableCell("Right");
            var story = new HeaderFooter { Table = table };
            foreach (var cell in table.Rows[0].Cells)
                story.Paragraphs.AddRange(cell.Paragraphs);
            if (footer) doc.FinalSectionHeadersFooters.Footer = story;
            else doc.FinalSectionHeadersFooters.Header = story;
            var source = TextDocument.CreateEmpty();
            source.Blocks.Clear();
            var first = new Paragraph();
            first.Runs.Add(new Run("Bold", RunFormatting.Default with { Bold = true }));
            source.Blocks.Add(first);
            source.Blocks.Add(new Paragraph("Second"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInHeaderFooter(footer, 1, 5);

            Assert.True(view.PasteKeepSourceFormatting(source));
            Assert.Equal("Left", table.Rows[0].Cells[0].PlainText);
            Assert.Equal("Right", table.Rows[0].Cells[2].PlainText);
            var middle = table.Rows[0].Cells[1].Paragraphs;
            Assert.Equal(new[] { "AlphaBold", "SecondOmega" }, middle.Select(p => p.PlainText));
            Assert.Contains(middle[0].Runs, run => run.Text == "Bold" && run.Formatting.Bold);
            Assert.Same(middle[1], story.Paragraphs[2]);
            Assert.Equal(6, view.HeaderFooterCaretInfo!.Value.Offset);
            view.Undo();
            Assert.Equal("AlphaOmega", Assert.Single(table.Rows[0].Cells[1].Paragraphs).PlainText);
            view.Redo();
            Assert.Equal(new[] { "AlphaBold", "SecondOmega" },
                table.Rows[0].Cells[1].Paragraphs.Select(p => p.PlainText));
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rich_paste_preserves_runs_and_splits_at_story_caret(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            if (footer) doc.FinalSectionHeadersFooters.Footer = new HeaderFooter("AlphaOmega");
            else doc.FinalSectionHeadersFooters.Header = new HeaderFooter("AlphaOmega");
            var source = TextDocument.CreateEmpty();
            source.Blocks.Clear();
            var first = new Paragraph();
            first.Runs.Add(new Run("Bold", RunFormatting.Default with { Bold = true }));
            source.Blocks.Add(first);
            source.Blocks.Add(new Paragraph("Second"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInHeaderFooter(footer, 0, 5);

            Assert.True(view.PasteKeepSourceFormatting(source));
            var story = (footer ? doc.FinalSectionHeadersFooters.Footer : doc.FinalSectionHeadersFooters.Header)!;
            Assert.Equal(new[] { "AlphaBold", "SecondOmega" }, story.Paragraphs.Select(p => p.PlainText));
            Assert.Contains(story.Paragraphs[0].Runs, run => run.Text == "Bold" && run.Formatting.Bold);
            Assert.Equal(6, view.HeaderFooterCaretInfo!.Value.Offset);
            view.Undo();
            Assert.Equal("AlphaOmega", story.PlainText);
            view.Redo();
            Assert.Equal(new[] { "AlphaBold", "SecondOmega" }, story.Paragraphs.Select(p => p.PlainText));
        });
        Assert.True(ran);
    }
}
