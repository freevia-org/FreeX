using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewBookmarkedSectionBreakTests
{
    [Fact]
    public async Task Replacing_selection_preserves_crossing_bookmarks_and_removes_deleted_pairs()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var original = new Paragraph();
            foreach (var text in new[] { "Alpha", "B", "et", "a", "Omega" })
                original.Runs.Add(new Run(text));
            original.BookmarkNames.AddRange(["Across", "Deleted", "Suffix"]);
            original.BookmarkBoundaries.AddRange([
                new BookmarkBoundary("a", BookmarkBoundaryKind.Start, 0, "Across"),
                new BookmarkBoundary("b", BookmarkBoundaryKind.Start, 2, "Deleted"),
                new BookmarkBoundary("b", BookmarkBoundaryKind.End, 3),
                new BookmarkBoundary("c", BookmarkBoundaryKind.Start, 3, "Suffix"),
                new BookmarkBoundary("a", BookmarkBoundaryKind.End, 5),
                new BookmarkBoundary("c", BookmarkBoundaryKind.End, 5)]);
            doc.Blocks.Add(original);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.MoveCaretToBlockForTest(0, 9);
            for (var i = 0; i < 4; i++)
                view.SimulateKeyForTest(Key.Left, shift: true);
            view.InsertSectionBreak(SectionBreakKind.Continuous);
            var first = (Paragraph)doc.Blocks[0];
            var second = (Paragraph)doc.Blocks[1];
            Assert.Equal("Alpha", first.PlainText);
            Assert.Equal("Omega", second.PlainText);
            Assert.Contains("Across", first.BookmarkNames);
            Assert.Contains("Suffix", second.BookmarkNames);
            Assert.DoesNotContain("Deleted", first.BookmarkNames.Concat(second.BookmarkNames));
            Assert.DoesNotContain(first.BookmarkBoundaries.Concat(second.BookmarkBoundaries), b => b.PairKey == "b");
            Assert.Contains(second.BookmarkBoundaries, b => b.PairKey == "c" && b.Kind == BookmarkBoundaryKind.Start && b.RunIndex == 0);

            using var stream = new MemoryStream();
            DocxWriter.Write(doc, stream);
            stream.Position = 0;
            var reopened = DocxReader.Read(stream);
            var boundaries = reopened.Blocks.OfType<Paragraph>().SelectMany(p => p.BookmarkBoundaries).ToArray();
            Assert.Equal(2, boundaries.Count(b => b.Kind == BookmarkBoundaryKind.Start));
            Assert.Equal(2, boundaries.Count(b => b.Kind == BookmarkBoundaryKind.End));
            view.Undo();
            Assert.Same(original, Assert.Single(doc.Blocks));
        });
        Assert.True(ran);
    }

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
