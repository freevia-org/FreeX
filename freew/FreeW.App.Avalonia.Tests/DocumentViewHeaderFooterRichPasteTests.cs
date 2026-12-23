using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewHeaderFooterRichPasteTests
{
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
