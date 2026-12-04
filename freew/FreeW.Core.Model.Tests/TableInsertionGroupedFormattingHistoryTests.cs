namespace FreeW.Core.Model.Tests;

/// <summary>
/// Genuine dependent history: the formatting target exists only after the insertion child runs.
/// Keeping insertion node identities is necessary, but whole-composite Redo preflight must also
/// respect that creation dependency before this workflow can succeed.
/// </summary>
public sealed class TableInsertionGroupedFormattingHistoryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InsertThenFormatInOneGroupCanUndoAndRedoBothChildren(bool rowInsertion)
    {
        var document = new TextDocument(); var table = Table.Create(2, 2); document.Blocks.Add(table);
        var bus = new DocumentCommandBus(new Context(document));
        bus.BeginUndoGroup();
        bus.Execute(rowInsertion ? new InsertTableRowCommand(0, 1) : new InsertTableColumnCommand(0, 1));
        var row = table.Rows[rowInsertion ? 1 : 0]; var cell = row.Cells[rowInsertion ? 0 : 1];
        var paragraph = cell.Paragraphs[0]; var before = paragraph.Formatting;
        var after = before with { Alignment = TextAlignment.Center, SpaceBeforePt = 19 };
        var target = ParagraphFormattingTarget.ForCell(document, 0, rowInsertion ? 1 : 0,
            rowInsertion ? 0 : 1, 0, paragraph);
        bus.Execute(new SourceBoundParagraphFormattingCommand(target, after));
        bus.CommitUndoGroup("Insert and format table paragraph");
        paragraph.Formatting.Should().Be(after); target.IsCurrent.Should().BeTrue();

        bus.Undo().Should().BeTrue(); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        paragraph.Formatting.Should().Be(before); target.IsCurrent.Should().BeFalse();
        table.RowCount.Should().Be(2); table.Rows.Should().OnlyContain(r => r.Cells.Count == 2);

        // Existing Composite preflight rejects the detached target here, before insertion can redo.
        // This success expectation deliberately retains the real missing grouped-history contract.
        bus.Redo().Should().BeTrue();
        target.IsCurrent.Should().BeTrue(); table.Rows[rowInsertion ? 1 : 0].Should().BeSameAs(row);
        row.Cells[rowInsertion ? 0 : 1].Should().BeSameAs(cell);
        cell.Paragraphs[0].Should().BeSameAs(paragraph); paragraph.Formatting.Should().Be(after);
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        bus.Undo().Should().BeTrue(); paragraph.Formatting.Should().Be(before);
        table.RowCount.Should().Be(2); table.Rows.Should().OnlyContain(r => r.Cells.Count == 2);
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }
}
