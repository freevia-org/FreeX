using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewBookmarkedSectionBreakTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Split_preserves_a_bookmark_spanning_the_new_section(bool explicitBoundaries)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var original = new Paragraph();
            original.Runs.Add(new Run("Alpha"));
            original.Runs.Add(new Run("Omega"));
            original.BookmarkNames.Add("Target");
            if (explicitBoundaries)
            {
                original.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 0, "Target"));
                original.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.End, 2));
            }
            doc.Blocks.Add(original);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.MoveCaretToBlockForTest(0, 5);
            view.InsertSectionBreak(SectionBreakKind.Continuous);

            var first = (Paragraph)doc.Blocks[0];
            var second = (Paragraph)doc.Blocks[1];
            Assert.Equal("Alpha", first.PlainText);
            Assert.Equal("Omega", second.PlainText);
            var start = Assert.Single(first.BookmarkBoundaries, b => b.Kind == BookmarkBoundaryKind.Start);
            var end = Assert.Single(second.BookmarkBoundaries, b => b.Kind == BookmarkBoundaryKind.End);
            Assert.Equal(start.PairKey, end.PairKey);
            Assert.Contains("Target", first.BookmarkNames);
            Assert.Empty(second.BookmarkNames);

            using var stream = new MemoryStream();
            DocxWriter.Write(doc, stream);
            stream.Position = 0;
            var reopened = DocxReader.Read(stream);
            var paragraphs = reopened.Blocks.OfType<Paragraph>().ToArray();
            var reopenedStart = Assert.Single(paragraphs.SelectMany(p => p.BookmarkBoundaries),
                b => b.Kind == BookmarkBoundaryKind.Start && b.Name == "Target");
            Assert.Single(paragraphs.SelectMany(p => p.BookmarkBoundaries),
                b => b.Kind == BookmarkBoundaryKind.End && b.PairKey == reopenedStart.PairKey);
            view.Undo();
            Assert.Same(original, Assert.Single(doc.Blocks));
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(8, true)]
    public async Task Named_start_moves_with_its_run_boundary(int offset, bool startsInFirst)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Alpha"));
            paragraph.Runs.Add(new Run("Omega"));
            paragraph.BookmarkNames.Add("Target");
            paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 1, "Target"));
            paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.End, 2));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.MoveCaretToBlockForTest(0, offset);
            view.InsertSectionBreak(SectionBreakKind.NextPage);
            var first = (Paragraph)doc.Blocks[0];
            var second = (Paragraph)doc.Blocks[1];
            Assert.Contains("Target", (startsInFirst ? first : second).BookmarkNames);
            Assert.Empty((startsInFirst ? second : first).BookmarkNames);
            Assert.Single(first.BookmarkBoundaries.Concat(second.BookmarkBoundaries), b => b.Kind == BookmarkBoundaryKind.Start);
            Assert.Single(first.BookmarkBoundaries.Concat(second.BookmarkBoundaries), b => b.Kind == BookmarkBoundaryKind.End);
        });
        Assert.True(ran);
    }
}
