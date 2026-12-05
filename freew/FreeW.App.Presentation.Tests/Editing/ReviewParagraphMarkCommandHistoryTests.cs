using System.Text.Json;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class ReviewParagraphMarkCommandHistoryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PublicSingleMarkResolutionRestoresItsActualParagraphContainerAndBookmarks(bool acceptDeletion)
    {
        var document = new TextDocument();
        var first = First(acceptDeletion); var last = Last(); document.Blocks.AddRange([first, last]);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        var before = Snapshot(document); session.Commands.CanUndo.Should().BeFalse();
        var entry = session.Review.ListRevisions().Should().ContainSingle().Which;
        entry.Run.Should().BeNull(); entry.Paragraph.Should().BeSameAs(first);
        entry.Kind.Should().Be(acceptDeletion ? RevisionEntryKind.Deletion : RevisionEntryKind.Insertion);
        var target = session.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
        target!.IsCurrent(document).Should().BeTrue();
        session.Review.TryResolveRevision(target, Action(acceptDeletion)).Should().BeTrue();
        document.Blocks.Should().Equal(last); AssertMerged(last);
        var resolved = Snapshot(document); session.Commands.CanUndo.Should().BeTrue();
        session.Commands.Undo().Should().BeTrue(); Snapshot(document).Should().Be(before);
        document.Blocks.Should().Equal(first, last); session.Commands.CanUndo.Should().BeFalse();
        session.Commands.Redo().Should().BeTrue(); Snapshot(document).Should().Be(resolved); AssertMerged(last);
        session.Commands.CanRedo.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PublicBulkCellResolutionRestoresBookmarkMetadataAndRawChildHint(bool acceptDeletion)
    {
        var document = new TextDocument(); var table = Table.Create(1, 1); document.Blocks.Add(table);
        var cell = table.Rows[0].Cells[0]; var first = First(acceptDeletion); var last = Last(); var after = new Paragraph("AFTER");
        cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([first, last, after]);
        var child = Table.Create(1, 1); child.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("CHILD"));
        cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(2);
        var session = new DocumentEditingSession(); session.LoadDocument(document); var before = Snapshot(document);
        var entry = session.Review.ListRevisions().Should().ContainSingle().Which;
        entry.Run.Should().BeNull(); entry.Paragraph.Should().BeSameAs(first); session.Commands.CanUndo.Should().BeFalse();
        session.Review.TryResolveAllRevisions(Action(acceptDeletion)).Should().BeTrue();
        cell.Paragraphs.Should().Equal(last, after); cell.NestedTableParagraphOffsets.Should().Equal(1); AssertMerged(last);
        var resolved = Snapshot(document); session.Commands.CanUndo.Should().BeTrue();
        session.Commands.Undo().Should().BeTrue(); Snapshot(document).Should().Be(before);
        cell.Paragraphs.Should().Equal(first, last, after); cell.NestedTableParagraphOffsets.Should().Equal(2);
        cell.NestedTables.Should().Equal(child); session.Commands.CanUndo.Should().BeFalse();
        session.Commands.Redo().Should().BeTrue(); Snapshot(document).Should().Be(resolved); AssertMerged(last);
        cell.NestedTableParagraphOffsets.Should().Equal(1); session.Commands.CanRedo.Should().BeFalse();
    }

    private static RevisionResolutionAction Action(bool accept) => accept ? RevisionResolutionAction.Accept : RevisionResolutionAction.Reject;
    private static Paragraph First(bool accept) => new("LEFT ")
    {
        StyleId = "SameStyle", MarkRevision = accept ? RevisionKind.Deleted : RevisionKind.Inserted,
        MarkRevisionAuthor = "Fixture", MarkRevisionDateXml = "2026-01-01T00:00:00Z",
        BookmarkNames = { "First" }, BookmarkBoundaries = { new("range", BookmarkBoundaryKind.Start, 0, "Range") }
    };
    private static Paragraph Last() => new("RIGHT")
    { StyleId = "SameStyle", BookmarkNames = { "Last" }, BookmarkBoundaries = { new("range", BookmarkBoundaryKind.End, 1) } };
    private static void AssertMerged(Paragraph paragraph)
    {
        paragraph.PlainText.Should().Be("LEFT RIGHT"); paragraph.BookmarkNames.Should().Equal("First", "Last");
        paragraph.BookmarkBoundaries.Should().Equal(new BookmarkBoundary("range", BookmarkBoundaryKind.Start, 0, "Range"),
            new BookmarkBoundary("range", BookmarkBoundaryKind.End, 2));
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
