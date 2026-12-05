using System.Text.Json;

namespace FreeW.Core.Model.Tests;

/// <summary>Public review resolution must preserve canonical metadata through the real history bus.</summary>
public sealed class ParagraphMarkResolutionMetadataTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OrdinarySameStyleMarkMergeHasOneUndoRedoAndRetainsTheLaterParagraph(bool acceptDeletion)
    {
        var f = Create("body", acceptDeletion); var before = Snapshot(f.Document); AssertTarget(f, acceptDeletion);
        var runs = f.First.Runs.Concat(f.Second.Runs).ToArray();
        ResolveAll(f, acceptDeletion).Should().BeTrue();
        Current(f).Should().Equal(f.Second, f.After); f.Second.Runs.Should().Equal(runs);
        f.Second.PlainText.Should().Be("ABCD"); f.Second.StyleId.Should().Be("SameStyle");
        TrackChanges.HasRevisions(f.Document).Should().BeFalse();
        AssertHistory(f, before, () =>
        {
            Current(f).Should().Equal(f.Second, f.After); f.Second.Runs.Should().Equal(runs);
            f.Second.PlainText.Should().Be("ABCD");
        });
    }

    [Theory]
    [InlineData("body", true)]
    [InlineData("body", false)]
    [InlineData("cell", true)]
    [InlineData("cell", false)]
    [InlineData("nested", true)]
    [InlineData("nested", false)]
    public void BulkMarkMergeRebasesBothParagraphsBookmarkIdsAndNamesThroughUndoRedo(string owner, bool acceptDeletion)
    {
        var f = Create(owner, acceptDeletion); AddBookmarks(f); var before = Snapshot(f.Document);
        AssertTarget(f, acceptDeletion); var firstRuns = f.First.Runs.ToArray(); var lastRuns = f.Second.Runs.ToArray();
        ResolveAll(f, acceptDeletion).Should().BeTrue();
        AssertMergedBookmarks(f); f.Second.Runs.Should().Equal(firstRuns.Concat(lastRuns));
        AssertHistory(f, before, () => AssertMergedBookmarks(f));
    }

    [Theory]
    [InlineData("cell", "after", true)]
    [InlineData("cell", "after", false)]
    [InlineData("nested", "after", true)]
    [InlineData("nested", "after", false)]
    [InlineData("cell", "tied", true)]
    [InlineData("cell", "tied", false)]
    [InlineData("nested", "tied", true)]
    [InlineData("nested", "tied", false)]
    [InlineData("cell", "missing", true)]
    [InlineData("cell", "missing", false)]
    [InlineData("nested", "missing", true)]
    [InlineData("nested", "missing", false)]
    public void BulkMarkMergeRemapsExplicitChildHintsWithoutMaterializingMissingHints(string owner, string hint, bool acceptDeletion)
    {
        var f = Create(owner, acceptDeletion); var cell = f.Cell!;
        var child = Child("CHILD-A"); cell.NestedTables.Add(child);
        if (hint != "missing") cell.NestedTableParagraphOffsets.Add(2);
        if (hint == "tied") { cell.NestedTables.Add(Child("CHILD-B")); cell.NestedTableParagraphOffsets.Add(2); }
        var children = cell.NestedTables.ToArray();
        if (hint == "missing") BodyTableCellOrder.Blocks(cell).Should().Equal(child, f.First, f.Second, f.After);
        else BodyTableCellOrder.Blocks(cell).Should().Equal(new Block[] { f.First, f.Second }.Concat(children).Append(f.After));
        var before = Snapshot(f.Document); AssertTarget(f, acceptDeletion);

        ResolveAll(f, acceptDeletion).Should().BeTrue();
        AssertAfter(); AssertHistory(f, before, AssertAfter);

        void AssertAfter()
        {
            Current(f).Should().Equal(f.Second, f.After); cell.NestedTables.Should().Equal(children);
            if (hint == "missing")
            {
                cell.NestedTableParagraphOffsets.Should().BeEmpty();
                BodyTableCellOrder.Blocks(cell).Should().Equal(child, f.Second, f.After);
            }
            else
            {
                cell.NestedTableParagraphOffsets.Should().Equal(hint == "tied" ? new[] { 1, 1 } : new[] { 1 });
                BodyTableCellOrder.Blocks(cell).Should().Equal(new Block[] { f.Second }.Concat(children).Append(f.After));
            }
            AssertOuter(f);
        }
    }

    [Theory]
    [InlineData("body", true)]
    [InlineData("body", false)]
    [InlineData("cell", true)]
    [InlineData("cell", false)]
    [InlineData("nested", true)]
    [InlineData("nested", false)]
    public void PublicSingleMarkResolutionPreservesTheSameExactBookmarkMetadata(string owner, bool acceptDeletion)
    {
        var f = Create(owner, acceptDeletion); AddBookmarks(f); var entry = AssertTarget(f, acceptDeletion);
        // This is the actual public model API, not the UI single-entry command (which currently
        // declines null-Run mark entries). The separate bulk tests exercise owned Undo/Redo.
        (acceptDeletion ? RevisionList.Accept(f.Document, entry) : RevisionList.Reject(f.Document, entry)).Should().BeTrue();
        AssertMergedBookmarks(f); RevisionList.Enumerate(f.Document).Should().BeEmpty();
    }

    [Theory]
    [InlineData("cell", true)]
    [InlineData("cell", false)]
    [InlineData("nested", true)]
    [InlineData("nested", false)]
    public void PublicSingleMarkResolutionAlsoShiftsItsActualCellChildHint(string owner, bool acceptDeletion)
    {
        var f = Create(owner, acceptDeletion); var cell = f.Cell!; var child = Child("AFTER-MERGE");
        cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(2);
        BodyTableCellOrder.Blocks(cell).Should().Equal(f.First, f.Second, child, f.After);
        var entry = AssertTarget(f, acceptDeletion);

        (acceptDeletion ? RevisionList.Accept(f.Document, entry) : RevisionList.Reject(f.Document, entry)).Should().BeTrue();

        Current(f).Should().Equal(f.Second, f.After); cell.NestedTableParagraphOffsets.Should().Equal(1);
        BodyTableCellOrder.Blocks(cell).Should().Equal(f.Second, child, f.After);
        cell.NestedTables.Should().ContainSingle().Which.Should().BeSameAs(child); AssertOuter(f);
    }

    [Theory]
    [InlineData("body", true)]
    [InlineData("body", false)]
    [InlineData("cell", true)]
    [InlineData("cell", false)]
    [InlineData("nested", true)]
    [InlineData("nested", false)]
    public void LastEmptyBookmarkOnlyParagraphIsAnAnchorAndCannotBeDropped(string owner, bool acceptDeletion)
    {
        var f = Create(owner, acceptDeletion);
        // Make the actual marked first node the final paragraph in this owner. There is no
        // following paragraph to merge into, and no legacy name to conceal boundary-only anchors.
        f.First.Runs.Clear(); f.First.BookmarkNames.Should().BeEmpty();
        f.First.BookmarkBoundaries.AddRange([new("empty", BookmarkBoundaryKind.Start, 0, "EmptyAnchor"),
            new("empty", BookmarkBoundaryKind.End, 0)]);
        if (f.Cell is { } cell) { cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([f.After, f.First]); }
        else { f.Document.Blocks.Clear(); f.Document.Blocks.AddRange([f.After, f.First]); }
        var before = Snapshot(f.Document); AssertTarget(f, acceptDeletion);

        ResolveAll(f, acceptDeletion).Should().BeTrue();
        AssertAfter(); AssertHistory(f, before, AssertAfter);

        void AssertAfter()
        {
            Current(f).Should().Equal(f.After, f.First); f.First.MarkRevision.Should().Be(RevisionKind.None);
            f.First.Runs.Should().BeEmpty(); f.First.BookmarkBoundaries.Should().Equal(
                new BookmarkBoundary("empty", BookmarkBoundaryKind.Start, 0, "EmptyAnchor"),
                new BookmarkBoundary("empty", BookmarkBoundaryKind.End, 0));
            AssertOuter(f);
        }
    }

    [Theory]
    [InlineData("cell", true)]
    [InlineData("cell", false)]
    [InlineData("nested", true)]
    [InlineData("nested", false)]
    public void ChildBetweenTheSourceParagraphsCannotBeCrossedByAMetadataMerge(string owner, bool acceptDeletion)
    {
        var f = Create(owner, acceptDeletion); var cell = f.Cell!; var child = Child("BARRIER");
        cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(1);
        BodyTableCellOrder.Blocks(cell).Should().Equal(f.First, child, f.Second, f.After);
        var before = Snapshot(f.Document); var firstRuns = f.First.Runs.ToArray(); var secondRuns = f.Second.Runs.ToArray();
        AssertTarget(f, acceptDeletion);

        _ = ResolveAll(f, acceptDeletion);

        // This pins safety, not a new bool/mark policy: refusing the boundary or retaining its
        // safe structure must never concatenate text across the authored child-table barrier.
        BodyTableCellOrder.Blocks(cell).Should().Equal(f.First, child, f.Second, f.After);
        cell.NestedTableParagraphOffsets.Should().Equal(1); f.First.Runs.Should().Equal(firstRuns); f.Second.Runs.Should().Equal(secondRuns);
        cell.NestedTables.Should().ContainSingle().Which.Should().BeSameAs(child); AssertOuter(f);
        if (f.Bus.CanUndo)
        {
            f.Bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
            f.Bus.CanUndo.Should().BeFalse(); f.Bus.Redo().Should().BeTrue();
            BodyTableCellOrder.Blocks(cell).Should().Equal(f.First, child, f.Second, f.After);
            cell.NestedTableParagraphOffsets.Should().Equal(1);
        }
    }

    private static void AddBookmarks(Fixture f)
    {
        f.First.BookmarkNames.Add("FirstLegacy"); f.Second.BookmarkNames.Add("SecondLegacy");
        f.First.BookmarkBoundaries.AddRange([
            new("cross", BookmarkBoundaryKind.Start, 1, "Cross", ColumnFirst: 1, DisplacedByCustomXml: "next"),
            new("first", BookmarkBoundaryKind.Start, 0, "First"), new("first", BookmarkBoundaryKind.End, 2)]);
        f.Second.BookmarkBoundaries.AddRange([
            new("cross", BookmarkBoundaryKind.End, 1), new("second", BookmarkBoundaryKind.Start, 0, "Second"),
            new("second", BookmarkBoundaryKind.End, 2)]);
    }
    private static void AssertMergedBookmarks(Fixture f)
    {
        Current(f).Should().Equal(f.Second, f.After); f.Second.PlainText.Should().Be("ABCD");
        f.Second.BookmarkNames.Should().Equal("FirstLegacy", "SecondLegacy");
        f.Second.BookmarkBoundaries.Should().BeEquivalentTo(new BookmarkBoundary[]
        {
            new("cross", BookmarkBoundaryKind.Start, 1, "Cross", ColumnFirst: 1, DisplacedByCustomXml: "next"),
            new("first", BookmarkBoundaryKind.Start, 0, "First"), new("first", BookmarkBoundaryKind.End, 2),
            new("cross", BookmarkBoundaryKind.End, 3), new("second", BookmarkBoundaryKind.Start, 2, "Second"),
            new("second", BookmarkBoundaryKind.End, 4),
        });
        f.Second.MarkRevision.Should().Be(RevisionKind.None); AssertOuter(f);
    }
    private static RevisionEntry AssertTarget(Fixture f, bool acceptDeletion)
    {
        var entry = RevisionList.Enumerate(f.Document).Should().ContainSingle().Which;
        entry.Paragraph.Should().BeSameAs(f.First); entry.Run.Should().BeNull();
        entry.Kind.Should().Be(acceptDeletion ? RevisionEntryKind.Deletion : RevisionEntryKind.Insertion);
        entry.Author.Should().Be("Fixture"); entry.DateXml.Should().Be("2026-01-01T00:00:00Z");
        f.First.StyleId.Should().Be("SameStyle"); f.Second.StyleId.Should().Be("SameStyle");
        return entry;
    }
    private static bool ResolveAll(Fixture f, bool acceptDeletion) => acceptDeletion
        ? RevisionResolutionCoordinator.AcceptAll(f.Bus, f.Document) : RevisionResolutionCoordinator.RejectAll(f.Bus, f.Document);
    private static void AssertHistory(Fixture f, string before, Action after)
    {
        var resolved = Snapshot(f.Document); f.Bus.CanUndo.Should().BeTrue();
        f.Bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
        f.Bus.CanUndo.Should().BeFalse();
        f.Bus.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(resolved); after();
        f.Bus.CanRedo.Should().BeFalse();
    }
    private static void AssertOuter(Fixture f)
    {
        if (f.OuterCell is not { } outer) return;
        outer.Paragraphs.Should().Equal(f.OuterBefore!, f.OuterAfter!); outer.NestedTables.Should().ContainSingle().Which.Should().BeSameAs(f.OwnerTable);
        outer.NestedTableParagraphOffsets.Should().Equal(1);
    }
    private static Fixture Create(string owner, bool acceptDeletion)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var first = new Paragraph { StyleId = "SameStyle", MarkRevision = acceptDeletion ? RevisionKind.Deleted : RevisionKind.Inserted,
            MarkRevisionAuthor = "Fixture", MarkRevisionDateXml = "2026-01-01T00:00:00Z" };
        first.Runs.AddRange([new Run("A"), new Run("B")]);
        var second = new Paragraph { StyleId = "SameStyle" }; second.Runs.AddRange([new Run("C"), new Run("D")]);
        var after = new Paragraph("AFTER") { StyleId = "SameStyle" };
        Table? table = null; TableCell? cell = null; TableCell? outerCell = null; Paragraph? outerBefore = null; Paragraph? outerAfter = null;
        if (owner == "body") document.Blocks.AddRange([first, second, after]);
        else
        {
            table = Table.Create(1, 1); cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([first, second, after]);
            if (owner == "nested")
            {
                var outer = Table.Create(1, 1); outerCell = outer.Rows[0].Cells[0];
                outerBefore = new Paragraph("OUTER BEFORE"); outerAfter = new Paragraph("OUTER AFTER");
                outerCell.Paragraphs.Clear(); outerCell.Paragraphs.AddRange([outerBefore, outerAfter]);
                outerCell.NestedTables.Add(table); outerCell.NestedTableParagraphOffsets.Add(1); document.Blocks.Add(outer);
            }
            else document.Blocks.Add(table);
        }
        return new(document, new DocumentCommandBus(new Context(document)), first, second, after, table, cell, outerCell, outerBefore, outerAfter);
    }
    private static Table Child(string text)
    {
        var child = Table.Create(1, 1); child.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run(text)); return child;
    }
    private static Paragraph[] Current(Fixture f) => f.Cell?.Paragraphs.ToArray() ?? f.Document.Paragraphs.ToArray();
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
    private sealed record Fixture(TextDocument Document, DocumentCommandBus Bus, Paragraph First, Paragraph Second, Paragraph After,
        Table? OwnerTable, TableCell? Cell, TableCell? OuterCell, Paragraph? OuterBefore, Paragraph? OuterAfter);
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
