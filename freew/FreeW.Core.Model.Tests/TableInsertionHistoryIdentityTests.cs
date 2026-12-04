namespace FreeW.Core.Model.Tests;

public sealed class TableInsertionHistoryIdentityTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SeparateInsertionAndFormattingGesturesRedoTheOriginalParagraph(bool rowInsertion)
    {
        var document = new TextDocument(); var table = Table.Create(2, 2); document.Blocks.Add(table);
        table.ColumnWidthsPt.AddRange([80, 120]);
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(rowInsertion ? new InsertTableRowCommand(0, 1) : new InsertTableColumnCommand(0, 1));
        var row = table.Rows[rowInsertion ? 1 : 0]; var cell = row.Cells[rowInsertion ? 0 : 1];
        var source = cell.Paragraphs[0]; var insertedCells = rowInsertion ? row.Cells.ToArray()
            : table.Rows.Select(r => r.Cells[1]).ToArray();
        source.StyleId = "InsertedStyle";
        var mark = RunFormatting.Default with { Italic = true }; source.MarkFormatting = mark;
        source.Runs.Clear();
        var field = new Run("cached-source") { FieldKind = RunFieldKind.PageNumber };
        source.Runs.Add(field); source.Runs.Add(new Run("literal", RunFormatting.Default with { Bold = true }));
        var runs = source.Runs.ToArray(); var before = source.Formatting;
        var after = before with { Alignment = TextAlignment.Center, SpaceBeforePt = 17 };
        var target = ParagraphFormattingTarget.ForCell(document, 0, rowInsertion ? 1 : 0,
            rowInsertion ? 0 : 1, 0, source);
        bus.Execute(new SourceBoundParagraphFormattingCommand(target, after));

        bus.Undo().Should().BeTrue(); source.Formatting.Should().Be(before);
        bus.Undo().Should().BeTrue(); bus.CanUndo.Should().BeFalse(); target.IsCurrent.Should().BeFalse();
        table.RowCount.Should().Be(2); table.ColumnWidthsPt.Should().Equal(80, 120);
        bus.Redo().Should().BeTrue(); target.IsCurrent.Should().BeTrue();
        table.Rows[rowInsertion ? 1 : 0].Should().BeSameAs(row);
        (rowInsertion ? row.Cells.ToArray() : table.Rows.Select(r => r.Cells[1]).ToArray())
            .Zip(insertedCells).Should().OnlyContain(pair => ReferenceEquals(pair.First, pair.Second));
        cell.Paragraphs[0].Should().BeSameAs(source);
        bus.Redo().Should().BeTrue(); source.Formatting.Should().Be(after); bus.CanRedo.Should().BeFalse();
        source.StyleId.Should().Be("InsertedStyle"); source.MarkFormatting.Should().BeSameAs(mark);
        source.Runs.Zip(runs).Should().OnlyContain(pair => ReferenceEquals(pair.First, pair.Second));
        field.Text.Should().Be("cached-source"); field.FieldKind.Should().Be(RunFieldKind.PageNumber);
        source.Runs[1].Formatting.Bold.Should().BeTrue();
        table.ColumnWidthsPt.Should().Equal(rowInsertion ? new double[] { 80, 120 } : [80, 100, 120]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplacedTableRefusesGroupedReplayBeforeAnOrdinarySiblingChanges(bool rowInsertion)
    {
        var document = new TextDocument(); var body = new Paragraph("body");
        var table = Table.Create(2, 2); document.Blocks.Add(body); document.Blocks.Add(table);
        var before = body.Formatting; var after = before with { KeepWithNext = true };
        var bus = new DocumentCommandBus(new Context(document));
        bus.BeginUndoGroup(); bus.Execute(new SetParagraphFormattingCommand(0, after));
        bus.Execute(rowInsertion ? new InsertTableRowCommand(1, 1) : new InsertTableColumnCommand(1, 1));
        bus.CommitUndoGroup("Insert with sibling");
        var replacement = Table.Create(2, 2); document.Blocks[1] = replacement;
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        body.Formatting.Should().Be(after); replacement.RowCount.Should().Be(2);
        replacement.Rows.Should().OnlyContain(r => r.Cells.Count == 2);
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        document.Blocks[1] = table; bus.Undo().Should().BeTrue(); body.Formatting.Should().Be(before);
        document.Blocks[1] = replacement;
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        body.Formatting.Should().Be(before); replacement.RowCount.Should().Be(2);
        replacement.Rows.Should().OnlyContain(r => r.Cells.Count == 2);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        document.Blocks[1] = table; bus.Redo().Should().BeTrue(); body.Formatting.Should().Be(after);
        table.RowCount.Should().Be(rowInsertion ? 3 : 2);
        table.Rows.Should().OnlyContain(r => r.Cells.Count == (rowInsertion ? 2 : 3));
    }

    [Fact]
    public void RowReplayRetainsVerticalMergeAndAuthoredRevisionStamp()
    {
        var document = new TextDocument { TrackRevisions = true }; var table = Table.Create(2, 2);
        table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
        table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
        document.Blocks.Add(table); var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new InsertTableRowCommand(0, 1));
        var row = table.Rows[1]; var cells = row.Cells.ToArray();
        var author = row.RowRevisionAuthor; var date = row.RowRevisionDateXml;
        row.RowRevision.Should().Be(RevisionKind.Inserted);
        cells[0].VerticalMerge.Should().Be(VerticalMergeState.Continue);
        cells[1].VerticalMerge.Should().Be(VerticalMergeState.None);
        bus.Undo().Should().BeTrue(); bus.Redo().Should().BeTrue();
        table.Rows[1].Should().BeSameAs(row);
        row.Cells.Zip(cells).Should().OnlyContain(pair => ReferenceEquals(pair.First, pair.Second));
        row.RowRevision.Should().Be(RevisionKind.Inserted); row.RowRevisionAuthor.Should().Be(author);
        row.RowRevisionDateXml.Should().Be(date);
        cells[0].VerticalMerge.Should().Be(VerticalMergeState.Continue);
    }

    [Fact]
    public void ColumnReplayRetainsMixedSpanningAndInsertedCellsAndWidths()
    {
        var document = new TextDocument(); var table = Table.Create(2, 3);
        var merged = table.Rows[0].Cells[0]; merged.GridSpan = 2; table.Rows[0].Cells.RemoveAt(1);
        table.ColumnWidthsPt.AddRange([80, 100, 120]); document.Blocks.Add(table);
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new InsertTableColumnCommand(0, 1));
        var inserted = table.Rows[1].Cells[1]; var paragraph = inserted.Paragraphs[0];
        merged.GridSpan.Should().Be(3); table.Rows[0].Cells.Should().HaveCount(2);
        table.ColumnWidthsPt.Should().Equal(80, 100, 100, 120);
        bus.Undo().Should().BeTrue(); merged.GridSpan.Should().Be(2);
        table.ColumnWidthsPt.Should().Equal(80, 100, 120);
        bus.Redo().Should().BeTrue(); merged.GridSpan.Should().Be(3);
        table.Rows[0].Cells[0].Should().BeSameAs(merged); table.Rows[0].Cells.Should().HaveCount(2);
        table.Rows[1].Cells[1].Should().BeSameAs(inserted);
        inserted.Paragraphs[0].Should().BeSameAs(paragraph);
        table.ColumnWidthsPt.Should().Equal(80, 100, 100, 120);
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }
}
