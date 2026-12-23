using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Input;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewStoryManualBreakTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shift_enter_in_header_or_footer_creates_a_visual_line_and_undoes(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter("FirstSecond");
            if (footer) doc.FinalSectionHeadersFooters.Footer = story;
            else doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInHeaderFooter(footer, 0, 5);
            view.SimulateKeyForTest(Key.Enter, shift: true);
            var edited = footer ? doc.FinalSectionHeadersFooters.Footer! : doc.FinalSectionHeadersFooters.Header!;
            Assert.Equal("First\nSecond", edited.Paragraphs[0].PlainText);
            Assert.Single(edited.Paragraphs);
            var items = view.HeaderFooterItemsFull.Where(item => item.Text is "First" or "Second").ToArray();
            Assert.Equal(2, items.Length);
            Assert.True(items[1].Y > items[0].Y);
            var pdf = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
                .Where(op => op.Text is "First" or "Second").ToArray();
            Assert.Equal(2, pdf.Length);
            Assert.True(pdf[0].Y > pdf[1].Y);
            view.PlaceCaretInHeaderFooter(footer, 0, 2);
            view.SimulateKeyForTest(Key.Down);
            Assert.InRange(view.HeaderFooterCaretInfo!.Value.Offset, 6, 12);
            view.SimulateKeyForTest(Key.Home);
            Assert.Equal(6, view.HeaderFooterCaretInfo!.Value.Offset);
            view.SimulateKeyForTest(Key.End);
            Assert.Equal(12, view.HeaderFooterCaretInfo!.Value.Offset);
            view.Undo();
            var restored = footer ? doc.FinalSectionHeadersFooters.Footer! : doc.FinalSectionHeadersFooters.Header!;
            Assert.Equal("FirstSecond", restored.Paragraphs[0].PlainText);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Header_breaks_preserve_run_offsets_and_reset_tab_stops()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("A\tB\r\n"));
            paragraph.Runs.Add(new Run("C\tD\n", RunFormatting.Default with { Bold = true }));
            var story = new HeaderFooter();
            story.Paragraphs.Add(paragraph);
            doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var items = view.HeaderFooterItemsFull;
            var a = items.Single(item => item.Text == "A");
            var b = items.Single(item => item.Text == "B");
            var c = items.Single(item => item.Text == "C");
            var d = items.Single(item => item.Text == "D");
            Assert.Equal(a.X, c.X, 3);
            Assert.Equal(b.X, d.X, 3);
            Assert.True(c.Y > a.Y);
            view.PlaceCaretInHeaderFooter(false, 0, paragraph.PlainText.Length);
            view.SimulateKeyForTest(Key.Up);
            Assert.True(view.HeaderFooterCaretInfo!.Value.Offset < paragraph.PlainText.Length);
            view.PlaceCaretInHeaderFooter(false, 0, 5);
            view.InsertText("X");
            Assert.Equal("A\tB\r\nXC\tD\n", paragraph.PlainText);
        });
        Assert.True(ran);
    }
}
