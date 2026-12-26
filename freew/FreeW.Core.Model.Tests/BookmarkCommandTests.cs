namespace FreeW.Core.Model.Tests;

public sealed class BookmarkCommandTests
{
    [Fact]
    public void BookmarkUndoAndRedo_ResolveParagraphsAfterHostReplacesThem()
    {
        var doc = new TextDocument();
        var first = new Paragraph("First");
        var last = new Paragraph("Last");
        doc.Blocks.Add(first);
        doc.Blocks.Add(last);
        var bus = new DocumentCommandBus(new TestContext(doc));
        bus.Execute(new InsertBookmarkRangeCommand(first, 1, last, 2, "Range"));
        var firstCopy = new Paragraph("First");
        firstCopy.BookmarkNames.AddRange(first.BookmarkNames);
        firstCopy.BookmarkBoundaries.AddRange(first.BookmarkBoundaries);
        var lastCopy = new Paragraph("Last");
        lastCopy.BookmarkBoundaries.AddRange(last.BookmarkBoundaries);
        doc.Blocks[0] = firstCopy;
        doc.Blocks[1] = lastCopy;

        bus.Undo().Should().BeTrue();
        firstCopy.BookmarkNames.Should().BeEmpty();
        lastCopy.BookmarkBoundaries.Should().BeEmpty();
        bus.Redo().Should().BeTrue();
        firstCopy.BookmarkNames.Should().Equal("Range");
        lastCopy.BookmarkBoundaries.Should().ContainSingle();
        bus.Execute(new RemoveBookmarkAtCommand(Bookmarks.List(doc).Single()));
        var removedCopy = new Paragraph("First");
        removedCopy.Runs.Clear();
        removedCopy.Runs.AddRange(firstCopy.Runs);
        var removedLastCopy = new Paragraph("Last");
        removedLastCopy.Runs.Clear();
        removedLastCopy.Runs.AddRange(lastCopy.Runs);
        doc.Blocks[0] = removedCopy;
        doc.Blocks[1] = removedLastCopy;
        bus.Undo().Should().BeTrue();
        removedCopy.BookmarkNames.Should().Equal("Range");
        removedLastCopy.BookmarkBoundaries.Should().ContainSingle();
    }

    [Fact]
    public void InsertBookmarkRange_PreservesExistingBoundariesAndUndoAcrossParagraphs()
    {
        var first = new Paragraph("abcdef");
        var last = new Paragraph("uvwxyz");
        first.BookmarkNames.Add("Existing");
        first.BookmarkBoundaries.Add(new BookmarkBoundary("existing", BookmarkBoundaryKind.Start, 0, "Existing"));
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Add(first);
        doc.Blocks.Add(last);
        var bus = new DocumentCommandBus(new TestContext(doc));
        bus.Execute(new InsertBookmarkRangeCommand(first, 2, last, 3, "Range"));
        first.Runs.Take(first.BookmarkBoundaries.Single(b => b.Name == "Range").RunIndex)
            .Sum(r => r.Text.Length).Should().Be(2);
        last.Runs.Take(last.BookmarkBoundaries.Single().RunIndex).Sum(r => r.Text.Length).Should().Be(3);
        bus.Undo().Should().BeTrue();
        first.Runs.Should().ContainSingle();
        first.BookmarkNames.Should().Equal("Existing");
        last.BookmarkBoundaries.Should().BeEmpty();
        bus.Redo().Should().BeTrue();
        first.BookmarkNames.Should().Equal("Existing", "Range");
        last.BookmarkBoundaries.Should().ContainSingle();
    }

    [Fact]
    public void InsertBookmarkRange_SplitsBothEndsOfOneRunWithoutChangingText()
    {
        var paragraph = new Paragraph("abcdef");
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Add(paragraph);
        var bus = new DocumentCommandBus(new TestContext(doc));
        bus.Execute(new InsertBookmarkRangeCommand(paragraph, 2, paragraph, 4, "Range"));
        paragraph.Runs.Select(r => r.Text).Should().Equal("ab", "cd", "ef");
        paragraph.BookmarkBoundaries.Select(b => b.RunIndex).Should().Equal(1, 2);
        bus.Undo().Should().BeTrue();
        paragraph.Runs.Select(r => r.Text).Should().Equal("abcdef");
    }

    [Fact]
    public void RemoveBookmarkAt_RemovesAndRestoresTheMatchingCrossParagraphEnd()
    {
        var first = new Paragraph("First");
        var last = new Paragraph("Last");
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Add(first);
        doc.Blocks.Add(last);
        var bus = new DocumentCommandBus(new TestContext(doc));
        bus.Execute(new InsertBookmarkRangeCommand(first, 1, last, 2, "Range"));
        var location = Bookmarks.List(doc).Single();
        bus.Execute(new RemoveBookmarkAtCommand(location));
        first.BookmarkBoundaries.Should().BeEmpty();
        last.BookmarkBoundaries.Should().BeEmpty();
        bus.Undo().Should().BeTrue();
        first.BookmarkBoundaries.Should().ContainSingle();
        last.BookmarkBoundaries.Should().ContainSingle();
        bus.Redo().Should().BeTrue();
        last.BookmarkBoundaries.Should().BeEmpty();
    }

    [Fact]
    public void RemoveBookmark_RestoresNestedTableNamesAcrossUndoAndRedo()
    {
        var document = TextDocument.CreateEmpty();
        var outer = Table.Create(1, 1);
        var inner = Table.Create(1, 1);
        outer.Rows[0].Cells[0].NestedTables.Add(inner);
        var direct = outer.Rows[0].Cells[0].Paragraphs[0];
        var nested = inner.Rows[0].Cells[0].Paragraphs[0];
        direct.BookmarkNames.AddRange(["target", "direct"]);
        nested.BookmarkNames.AddRange(["nested", "target"]);
        document.Blocks.Add(outer);
        var bus = new DocumentCommandBus(new TestContext(document));

        bus.Execute(new RemoveBookmarkCommand("target"));
        direct.BookmarkNames.Should().Equal("direct");
        nested.BookmarkNames.Should().Equal("nested");
        bus.Undo().Should().BeTrue();
        direct.BookmarkNames.Should().Equal("target", "direct");
        nested.BookmarkNames.Should().Equal("nested", "target");
        bus.Redo().Should().BeTrue();
        direct.BookmarkNames.Should().Equal("direct");
        nested.BookmarkNames.Should().Equal("nested");
    }

    [Fact]
    public void SetParagraphBookmarkName_PreservesSiblingNamesAcrossUndoAndRedo()
    {
        var paragraph = new Paragraph("Target");
        paragraph.BookmarkNames.AddRange(["old", "sibling"]);
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 0, "old"));
        var document = new TextDocument();
        document.Blocks.Add(paragraph);
        var bus = new DocumentCommandBus(new TestContext(document));

        bus.Execute(new SetParagraphBookmarkNameCommand(0, "replacement"));
        paragraph.BookmarkNames.Should().Equal("replacement", "sibling");
        paragraph.BookmarkBoundaries.Single().Name.Should().Be("replacement");

        bus.Undo().Should().BeTrue();
        paragraph.BookmarkNames.Should().Equal("old", "sibling");
        paragraph.BookmarkBoundaries.Single().Name.Should().Be("old");

        bus.Redo().Should().BeTrue();
        paragraph.BookmarkNames.Should().Equal("replacement", "sibling");
    }

    [Fact]
    public void RemoveBookmark_PreservesEveryParagraphNameListAcrossUndoAndRedo()
    {
        var first = new Paragraph("First");
        first.BookmarkNames.AddRange(["target", "first-control"]);
        var second = new Paragraph("Second");
        second.BookmarkNames.AddRange(["second-control", "target"]);
        var document = new TextDocument();
        document.Blocks.Add(first);
        document.Blocks.Add(second);
        var bus = new DocumentCommandBus(new TestContext(document));

        bus.Execute(new RemoveBookmarkCommand("target"));
        first.BookmarkNames.Should().Equal("first-control");
        second.BookmarkNames.Should().Equal("second-control");

        bus.Undo().Should().BeTrue();
        first.BookmarkNames.Should().Equal("target", "first-control");
        second.BookmarkNames.Should().Equal("second-control", "target");

        bus.Redo().Should().BeTrue();
        first.BookmarkNames.Should().Equal("first-control");
        second.BookmarkNames.Should().Equal("second-control");
    }

    // Contrast with RemoveBookmark_PreservesEveryParagraphNameListAcrossUndoAndRedo above:
    // RemoveBookmarkAtCommand targets one specific paragraph (by BookmarkLocation), not every paragraph
    // sharing the name — this is the fix for the confirmed HIGH finding (Bookmark Manager's Delete
    // silently destroying an unrelated duplicate-named bookmark).
    [Fact]
    public void RemoveBookmarkAt_TargetsOnlyTheSelectedInstanceAcrossUndoAndRedo()
    {
        var first = new Paragraph("First");
        first.BookmarkNames.AddRange(["target", "first-control"]);
        var second = new Paragraph("Second");
        second.BookmarkNames.AddRange(["second-control", "target"]);
        var document = new TextDocument();
        document.Blocks.Add(first);
        document.Blocks.Add(second);
        var bus = new DocumentCommandBus(new TestContext(document));

        bus.Execute(new RemoveBookmarkAtCommand(new BookmarkLocation("target", 1)));
        first.BookmarkNames.Should().Equal("target", "first-control"); // the first paragraph's own 'target' bookmark must survive
        second.BookmarkNames.Should().Equal("second-control");

        bus.Undo().Should().BeTrue();
        first.BookmarkNames.Should().Equal("target", "first-control");
        second.BookmarkNames.Should().Equal("second-control", "target");

        bus.Redo().Should().BeTrue();
        first.BookmarkNames.Should().Equal("target", "first-control");
        second.BookmarkNames.Should().Equal("second-control");
    }

    private sealed class TestContext(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document { get; } = document;
    }
}
