namespace FreeW.Core.Model.Tests;

public sealed class SplitTableCellParagraphCommandTests
{
    [Fact]
    public void Split_ReplacesSelectionAndRestoresParagraphAndNestedOffsetsOnUndoRedo()
    {
        var (context, cell) = CreateContext(new Paragraph("abcdef"));
        cell.NestedTables.Add(Table.Create(1, 1));
        cell.NestedTableParagraphOffsets.Add(1);
        var original = cell.Paragraphs[0];
        var command = new SplitTableCellParagraphCommand(0, new TableParagraphAddress(0, 0, 0), 4, 2);
        var bus = new DocumentCommandBus(context);

        command.HasEffect(context).Should().BeTrue();
        bus.Execute(command);
        cell.Paragraphs.Select(p => p.PlainText).Should().Equal("ab", "ef");
        cell.NestedTableParagraphOffsets.Should().Equal(2);
        bus.Undo().Should().BeTrue();
        cell.Paragraphs.Single().Should().BeSameAs(original);
        cell.NestedTableParagraphOffsets.Should().Equal(1);
        bus.Redo().Should().BeTrue();
        cell.Paragraphs.Select(p => p.PlainText).Should().Equal("ab", "ef");
        cell.NestedTableParagraphOffsets.Should().Equal(2);
    }

    [Fact]
    public void InvalidAddressOrProtectedSelection_DoesNotChangeDocumentOrClearRedo()
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("1") { FieldKind = RunFieldKind.PageNumber });
        var (context, cell) = CreateContext(paragraph);
        var bus = new DocumentCommandBus(context);
        bus.Execute(new SplitTableCellParagraphCommand(0, new TableParagraphAddress(0, 0, 0), 0, 0));
        bus.Undo().Should().BeTrue();

        var invalid = new SplitTableCellParagraphCommand(0, new TableParagraphAddress(1, 0, 0), 0, 0);
        var protectedRange = new SplitTableCellParagraphCommand(0, new TableParagraphAddress(0, 0, 0), 0, 1);
        invalid.HasEffect(context).Should().BeFalse();
        protectedRange.HasEffect(context).Should().BeFalse();
        bus.Execute(invalid);
        bus.Execute(protectedRange);
        bus.CanRedo.Should().BeTrue();
        cell.Paragraphs.Single().Should().BeSameAs(paragraph);
        bus.Redo().Should().BeTrue();
    }

    [Fact]
    public void TrackedSplit_MarksParagraphBoundaryAndSelectedText()
    {
        var (context, cell) = CreateContext(new Paragraph("abcdef"));
        var command = new SplitTableCellParagraphCommand(0, new TableParagraphAddress(0, 0, 0), 2, 4, "Alice", "2026-01-01T00:00:00Z");
        var bus = new DocumentCommandBus(context);

        command.HasEffect(context).Should().BeTrue();
        bus.Execute(command);
        cell.Paragraphs[0].MarkRevision.Should().Be(RevisionKind.Inserted);
        cell.Paragraphs[0].MarkRevisionAuthor.Should().Be("Alice");
        cell.Paragraphs[1].Runs.Should().Contain(r => r.Text == "cd" && r.Revision == RevisionKind.Deleted);
        bus.Undo().Should().BeTrue();
        cell.Paragraphs.Single().PlainText.Should().Be("abcdef");
    }

    private static (Context Context, TableCell Cell) CreateContext(Paragraph paragraph)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var table = Table.Create(1, 1);
        var cell = table.Rows[0].Cells[0];
        cell.Paragraphs.Clear();
        cell.Paragraphs.Add(paragraph);
        document.Blocks.Add(table);
        return (new Context(document), cell);
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }
}
