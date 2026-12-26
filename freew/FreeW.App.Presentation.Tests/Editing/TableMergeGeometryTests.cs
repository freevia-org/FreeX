using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class TableMergeGeometryTests
{
    private static DocumentEditingSession Session(Table table)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(table);
        var session = new DocumentEditingSession();
        session.LoadDocument(document);
        return session;
    }

    [Fact]
    public void Vertical_merge_expands_to_whole_horizontal_spans_and_is_undoable()
    {
        var table = Table.Create(2, 3);
        table.Rows[0].Cells[0] = new TableCell("Top") { GridSpan = 2 };
        table.Rows[0].Cells.RemoveAt(1);
        table.Rows[0].Cells[1] = new TableCell("Outside top");
        table.Rows[1].Cells[0] = new TableCell("Bottom left");
        table.Rows[1].Cells[1] = new TableCell("Bottom right");
        table.Rows[1].Cells[2] = new TableCell("Outside bottom");
        var session = Session(table);
        var first = new DocumentTableCellAddress(0, 0, 0);
        var last = new DocumentTableCellAddress(0, 1, 0);

        Assert.True(session.Tables.MergeCells(first, last).Applied);
        Assert.Equal(2, table.Rows[0].Cells[0].GridSpan);
        Assert.Equal(2, table.Rows[1].Cells[0].GridSpan);
        Assert.Equal(VerticalMergeState.Restart, table.Rows[0].Cells[0].VerticalMerge);
        Assert.Equal(VerticalMergeState.Continue, table.Rows[1].Cells[0].VerticalMerge);
        Assert.Equal("Top\nBottom left\nBottom right", table.Rows[0].Cells[0].PlainText);
        Assert.Equal("Outside bottom", table.Rows[1].Cells[1].PlainText);

        Assert.True(session.Commands.Undo());
        Assert.Equal(3, table.Rows[1].Cells.Count);
        Assert.Equal("Bottom right", table.Rows[1].Cells[1].PlainText);
        Assert.True(session.Commands.Redo());
        Assert.Equal(2, table.Rows[1].Cells[0].GridSpan);
    }

    [Fact]
    public void Merge_including_a_continuation_expands_to_its_restart()
    {
        var table = Table.Create(3, 2);
        table.Rows[0].Cells[0] = new TableCell("A0") { VerticalMerge = VerticalMergeState.Restart };
        table.Rows[0].Cells[1] = new TableCell("B0");
        table.Rows[1].Cells[0] = new TableCell("") { VerticalMerge = VerticalMergeState.Continue };
        table.Rows[1].Cells[1] = new TableCell("B1");
        table.Rows[2].Cells[0] = new TableCell("A2");
        table.Rows[2].Cells[1] = new TableCell("B2");
        var session = Session(table);

        Assert.True(session.Tables.MergeCells(new(0, 1, 0), new(0, 2, 1)).Applied);
        Assert.Equal(2, table.Rows[0].Cells[0].GridSpan);
        Assert.All(table.Rows.Skip(1), row =>
        {
            Assert.Equal(2, row.Cells[0].GridSpan);
            Assert.Equal(VerticalMergeState.Continue, row.Cells[0].VerticalMerge);
        });
        foreach (var text in new[] { "A0", "B0", "B1", "A2", "B2" })
            Assert.Contains(text, table.Rows[0].Cells[0].PlainText);
        Assert.True(session.Commands.Undo());
        Assert.Equal(VerticalMergeState.Continue, table.Rows[1].Cells[0].VerticalMerge);
        Assert.Equal("B1", table.Rows[1].Cells[1].PlainText);
    }

    [Fact]
    public void Orphan_vertical_continuation_is_not_mutated()
    {
        var table = Table.Create(2, 2);
        table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Continue;
        var session = Session(table);
        Assert.False(session.Tables.MergeCells(new(0, 0, 0), new(0, 1, 1)).Applied);
        Assert.Equal(2, table.Rows[0].Cells.Count);
        Assert.Equal(VerticalMergeState.Continue, table.Rows[0].Cells[0].VerticalMerge);
        Assert.False(session.Commands.Undo());
    }
}
