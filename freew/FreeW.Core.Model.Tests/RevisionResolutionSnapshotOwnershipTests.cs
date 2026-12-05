using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class RevisionResolutionSnapshotOwnershipTests
{
    [Theory]
    [InlineData("root", true)]
    [InlineData("root", false)]
    [InlineData("row", true)]
    [InlineData("row", false)]
    [InlineData("cell", true)]
    [InlineData("cell", false)]
    [InlineData("child", true)]
    [InlineData("child", false)]
    [InlineData("hint", true)]
    [InlineData("hint", false)]
    public void AppliedSourceOwnershipIsValidatedBeforeRestoringAnyEarlierParagraph(string foreignKind, bool acceptDeletion)
    {
        var f = Create(acceptDeletion); var before = Snapshot(f.Document);
        var entries = RevisionList.Enumerate(f.Document);
        entries.Should().HaveCount(2); entries.Should().OnlyContain(entry => entry.Run == null);
        entries[0].Paragraph.Should().BeSameAs(f.SafeFirst); entries[1].Paragraph.Should().BeSameAs(f.CellFirst);
        (acceptDeletion ? RevisionResolutionCoordinator.AcceptAll(f.Bus, f.Document)
            : RevisionResolutionCoordinator.RejectAll(f.Bus, f.Document)).Should().BeTrue();
        f.SafeLast.PlainText.Should().Be("SAFE END"); f.SafeLast.BookmarkNames.Should().Equal("SafeFirst", "SafeLast");
        f.Cell.Paragraphs.Should().Equal(f.CellLast, f.After); f.Cell.NestedTableParagraphOffsets.Should().Equal(1);
        var resolved = Snapshot(f.Document);
        var restoreForeignOwner = ReplaceAppliedOwner(f, foreignKind);
        var foreign = Snapshot(f.Document); var oldTable = JsonSerializer.Serialize(f.Table); var oldCell = JsonSerializer.Serialize(f.Cell);

        Action undo = () => f.Bus.Undo();
        undo.Should().Throw<InvalidOperationException>();

        Snapshot(f.Document).Should().Be(foreign, "no earlier paragraph/bookmark/container restore may precede ownership validation");
        JsonSerializer.Serialize(f.Table).Should().Be(oldTable); JsonSerializer.Serialize(f.Cell).Should().Be(oldCell);
        f.SafeLast.PlainText.Should().Be("SAFE END"); f.SafeLast.BookmarkNames.Should().Equal("SafeFirst", "SafeLast");
        f.Bus.CanUndo.Should().BeTrue(); f.Bus.CanRedo.Should().BeFalse();
        restoreForeignOwner(); Snapshot(f.Document).Should().Be(resolved);
        // Applied hints are 1, original hints are 2. A correct guard accepts repaired applied ownership,
        // then restores the original graph; comparing live hints with the original would reject this Undo.
        f.Bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before); f.Bus.CanUndo.Should().BeFalse();
        f.Cell.NestedTableParagraphOffsets.Should().Equal(2); f.Cell.Paragraphs.Should().Equal(f.CellFirst, f.CellLast, f.After);
        f.Bus.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(resolved); f.Bus.CanRedo.Should().BeFalse();
    }

    private static Action ReplaceAppliedOwner(Fixture f, string kind)
    {
        var clone = (Table)DocumentModelCloner.CloneBlock(f.Table, RevisionClonePolicy.Preserve);
        switch (kind)
        {
            case "root":
                var index = f.Document.Blocks.IndexOf(f.Table); index.Should().BeGreaterThanOrEqualTo(0);
                f.Document.Blocks[index] = clone; return () => f.Document.Blocks[index] = f.Table;
            case "row":
                f.Table.Rows[0] = clone.Rows[0]; return () => f.Table.Rows[0] = f.Row;
            case "cell":
                f.Row.Cells[0] = clone.Rows[0].Cells[0]; return () => f.Row.Cells[0] = f.Cell;
            case "child":
                f.Cell.NestedTables[0] = (Table)DocumentModelCloner.CloneBlock(f.Child, RevisionClonePolicy.Preserve);
                return () => f.Cell.NestedTables[0] = f.Child;
            case "hint":
                f.Cell.NestedTableParagraphOffsets[0] = 0;
                return () => f.Cell.NestedTableParagraphOffsets[0] = 1;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }
    private static Fixture Create(bool acceptDeletion)
    {
        var revision = acceptDeletion ? RevisionKind.Deleted : RevisionKind.Inserted;
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var safeFirst = Marked("SAFE ", revision); safeFirst.BookmarkNames.Add("SafeFirst");
        safeFirst.BookmarkBoundaries.Add(new("safe", BookmarkBoundaryKind.Start, 0, "Safe"));
        var safeLast = new Paragraph("END") { StyleId = "SameStyle" }; safeLast.BookmarkNames.Add("SafeLast");
        safeLast.BookmarkBoundaries.Add(new("safe", BookmarkBoundaryKind.End, 1));
        document.Blocks.AddRange([safeFirst, safeLast]);
        var table = Table.Create(1, 1); var row = table.Rows[0]; var cell = row.Cells[0];
        var cellFirst = Marked("FIRST", revision); var cellLast = new Paragraph("NEXT") { StyleId = "SameStyle" };
        var after = new Paragraph("AFTER"); cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([cellFirst, cellLast, after]);
        var child = Table.Create(1, 1); child.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("CHILD"));
        cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(2); document.Blocks.Add(table);
        return new(document, new DocumentCommandBus(new Context(document)), safeFirst, safeLast, table, row, cell, cellFirst, cellLast, after, child);
    }
    private static Paragraph Marked(string text, RevisionKind revision) => new(text)
    {
        StyleId = "SameStyle", MarkRevision = revision, MarkRevisionAuthor = "Fixture", MarkRevisionDateXml = "2026-01-01T00:00:00Z"
    };
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
    private sealed record Fixture(TextDocument Document, DocumentCommandBus Bus, Paragraph SafeFirst, Paragraph SafeLast,
        Table Table, TableRow Row, TableCell Cell, Paragraph CellFirst, Paragraph CellLast, Paragraph After, Table Child);
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
