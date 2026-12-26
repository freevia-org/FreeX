using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewMultiParagraphSectionBreakTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Replacing_multiple_paragraphs_keeps_surviving_bookmarks_and_fields(bool reverse)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Paragraph();
            first.Runs.AddRange([new Run("Alpha"), new Run("cut")]);
            first.BookmarkNames.Add("Across");
            first.BookmarkBoundaries.Add(new BookmarkBoundary("a", BookmarkBoundaryKind.Start, 0, "Across"));
            var middle = new Paragraph("Middle");
            middle.BookmarkNames.AddRange(["Deleted", "Suffix"]);
            middle.BookmarkBoundaries.AddRange([
                new BookmarkBoundary("b", BookmarkBoundaryKind.Start, 0, "Deleted"),
                new BookmarkBoundary("b", BookmarkBoundaryKind.End, 1),
                new BookmarkBoundary("c", BookmarkBoundaryKind.Start, 1, "Suffix")]);
            var last = new Paragraph();
            last.Runs.AddRange([new Run("drop"), new Run("Omega"), Run.DateField("DATE")]);
            last.BookmarkBoundaries.AddRange([
                new BookmarkBoundary("a", BookmarkBoundaryKind.End, 2),
                new BookmarkBoundary("c", BookmarkBoundaryKind.End, 3)]);
            doc.Blocks.AddRange([first, middle, last]);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            if (reverse) view.SetBodySelectionForTest(2, 4, 0, 5);
            else view.SetBodySelectionForTest(0, 5, 2, 4);
            view.InsertSectionBreak(SectionBreakKind.Continuous);

            var head = Assert.IsType<Paragraph>(doc.Blocks[0]);
            var tail = Assert.IsType<Paragraph>(doc.Blocks[1]);
            Assert.Equal("Alpha", head.PlainText);
            Assert.Equal("OmegaDATE", tail.PlainText);
            Assert.Contains("Across", head.BookmarkNames);
            Assert.Contains("Suffix", tail.BookmarkNames);
            Assert.DoesNotContain("Deleted", head.BookmarkNames.Concat(tail.BookmarkNames));
            Assert.Single(tail.Runs, run => run.FieldKind == RunFieldKind.Date);
            using var stream = new MemoryStream();
            DocxWriter.Write(doc, stream);
            stream.Position = 0;
            var reopened = DocxReader.Read(stream);
            var boundaries = reopened.Blocks.OfType<Paragraph>().SelectMany(p => p.BookmarkBoundaries).ToArray();
            Assert.Equal(2, boundaries.Count(b => b.Kind == BookmarkBoundaryKind.Start));
            Assert.Equal(2, boundaries.Count(b => b.Kind == BookmarkBoundaryKind.End));
            view.Undo();
            Assert.Equal(new Block[] { first, middle, last }, doc.Blocks);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Replacing_part_of_a_field_does_not_mutate_the_document()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Paragraph("Alpha");
            first.Runs.Add(Run.DateField("DATE"));
            var last = new Paragraph("Omega");
            doc.Blocks.AddRange([first, last]);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.SetBodySelectionForTest(0, 7, 1, 2);
            view.InsertSectionBreak(SectionBreakKind.Continuous);
            Assert.Equal(new Block[] { first, last }, doc.Blocks);
        });
        Assert.True(ran);
    }
}
