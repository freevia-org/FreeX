using Avalonia;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewBlankPageTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Blank_page_replaces_selection_at_caret_and_keeps_section(bool reverse)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var section = new Section(new PageSettings { WidthPt = 700 }, SectionBreakKind.NextPage);
            var original = new Paragraph("AlphaCUTOmega") { SectionBreak = section };
            doc.Blocks.Add(original);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            if (reverse) view.SetBodySelectionForTest(0, 8, 0, 5);
            else view.SetBodySelectionForTest(0, 5, 0, 8);

            view.InsertBlankPage();

            Assert.Equal(3, doc.Blocks.Count);
            var head = Assert.IsType<Paragraph>(doc.Blocks[0]);
            var blank = Assert.IsType<Paragraph>(doc.Blocks[1]);
            var tail = Assert.IsType<Paragraph>(doc.Blocks[2]);
            Assert.Equal("Alpha", head.PlainText);
            Assert.Empty(blank.PlainText);
            Assert.Equal("Omega", tail.PlainText);
            Assert.True(blank.Formatting.PageBreakBefore);
            Assert.True(tail.Formatting.PageBreakBefore);
            Assert.Null(head.SectionBreak);
            Assert.Same(section, tail.SectionBreak);
            using var stream = new MemoryStream();
            DocxWriter.Write(doc, stream);
            stream.Position = 0;
            var reopened = DocxReader.Read(stream).Blocks.OfType<Paragraph>().ToArray();
            Assert.True(reopened[1].Formatting.PageBreakBefore);
            Assert.True(reopened[2].Formatting.PageBreakBefore);
            view.Undo();
            Assert.Same(original, Assert.Single(doc.Blocks));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Blank_page_at_document_start_does_not_insert_two_empty_pages()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Body"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.SetBodySelectionForTest(0, 0, 0, 0);
            view.InsertBlankPage();
            Assert.Equal(2, doc.Blocks.Count);
            Assert.Empty(Assert.IsType<Paragraph>(doc.Blocks[0]).PlainText);
            var body = Assert.IsType<Paragraph>(doc.Blocks[1]);
            Assert.Equal("Body", body.PlainText);
            Assert.True(body.Formatting.PageBreakBefore);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Blank_page_is_present_in_print_layout()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("AlphaOmega"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.SetBodySelectionForTest(0, 5, 0, 5);
            view.InsertBlankPage();
            var pages = view.BuildPdfContent().Pages;
            Assert.Equal(3, pages.Count);
            string Text(int page) => string.Concat(pages[page].Ops.OfType<PdfText>().Select(t => t.Text));
            Assert.Contains("Alpha", Text(0));
            Assert.Empty(Text(1));
            Assert.Contains("Omega", Text(2));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Blank_page_across_paragraphs_preserves_surviving_bookmark_boundaries()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Paragraph("AlphaCUT");
            first.BookmarkNames.Add("Across");
            first.BookmarkBoundaries.Add(new BookmarkBoundary("a", BookmarkBoundaryKind.Start, 0, "Across"));
            var last = new Paragraph("CUTOmega");
            last.BookmarkBoundaries.Add(new BookmarkBoundary("a", BookmarkBoundaryKind.End, 1));
            doc.Blocks.AddRange([first, last]);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.SetBodySelectionForTest(0, 5, 1, 3);
            view.InsertBlankPage();
            var head = Assert.IsType<Paragraph>(doc.Blocks[0]);
            var tail = Assert.IsType<Paragraph>(doc.Blocks[2]);
            Assert.Equal("Alpha", head.PlainText);
            Assert.Equal("Omega", tail.PlainText);
            Assert.Contains("Across", head.BookmarkNames);
            Assert.Contains(tail.BookmarkBoundaries, b => b.Kind == BookmarkBoundaryKind.End);
            view.Undo();
            Assert.Equal(new Block[] { first, last }, doc.Blocks);
        });
        Assert.True(ran);
    }
}
