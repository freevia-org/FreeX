using FreeX.Core.Model;
using FreeX.Core.Commands;
using FluentAssertions;

namespace FreeX.Core.Calc.Tests;

public partial class SortFilterTests
{
    [Fact]
    public void Sort_Range_AscendingByFirstColumn()
    {
        var (wb, sheet, ctx) = MakeContext();
        var sid = sheet.Id;

        // A1=3, A2=1, A3=2
        sheet.SetCell(new CellAddress(sid, 1, 1), new NumberValue(3));
        sheet.SetCell(new CellAddress(sid, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sid, 3, 1), new NumberValue(2));

        var range = new GridRange(
            new CellAddress(sid, 1, 1),
            new CellAddress(sid, 3, 1));

        var cmd = new SortCommand(sid, range, sortByColOffset: 0, ascending: true);
        var outcome = cmd.Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.GetValue(new CellAddress(sid, 1, 1)).Should().Be(new NumberValue(1));
        sheet.GetValue(new CellAddress(sid, 2, 1)).Should().Be(new NumberValue(2));
        sheet.GetValue(new CellAddress(sid, 3, 1)).Should().Be(new NumberValue(3));
    }

    [Fact]
    public void Sort_Range_DescendingByFirstColumn()
    {
        var (wb, sheet, ctx) = MakeContext();
        var sid = sheet.Id;

        // A1=3, A2=1, A3=2
        sheet.SetCell(new CellAddress(sid, 1, 1), new NumberValue(3));
        sheet.SetCell(new CellAddress(sid, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sid, 3, 1), new NumberValue(2));

        var range = new GridRange(
            new CellAddress(sid, 1, 1),
            new CellAddress(sid, 3, 1));

        var cmd = new SortCommand(sid, range, sortByColOffset: 0, ascending: false);
        var outcome = cmd.Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.GetValue(new CellAddress(sid, 1, 1)).Should().Be(new NumberValue(3));
        sheet.GetValue(new CellAddress(sid, 2, 1)).Should().Be(new NumberValue(2));
        sheet.GetValue(new CellAddress(sid, 3, 1)).Should().Be(new NumberValue(1));
    }

    [Fact]
    public void Sort_Revert_RestoresOriginalOrder()
    {
        var (wb, sheet, ctx) = MakeContext();
        var sid = sheet.Id;

        sheet.SetCell(new CellAddress(sid, 1, 1), new NumberValue(3));
        sheet.SetCell(new CellAddress(sid, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sid, 3, 1), new NumberValue(2));

        var range = new GridRange(
            new CellAddress(sid, 1, 1),
            new CellAddress(sid, 3, 1));

        var cmd = new SortCommand(sid, range, sortByColOffset: 0, ascending: true);
        cmd.Apply(ctx);
        cmd.Revert(ctx);

        sheet.GetValue(new CellAddress(sid, 1, 1)).Should().Be(new NumberValue(3));
        sheet.GetValue(new CellAddress(sid, 2, 1)).Should().Be(new NumberValue(1));
        sheet.GetValue(new CellAddress(sid, 3, 1)).Should().Be(new NumberValue(2));
    }

    [Fact]
    public void Sort_CommandBus_Redo_ReappliesSortAndCanUndoAgain()
    {
        var (wb, sheet, _) = MakeContext();
        var sid = sheet.Id;
        var bus = new CommandBus(_ => new TestCommandContext(wb));

        sheet.SetCell(new CellAddress(sid, 1, 1), new NumberValue(3));
        sheet.SetCell(new CellAddress(sid, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sid, 3, 1), new NumberValue(2));

        var range = new GridRange(
            new CellAddress(sid, 1, 1),
            new CellAddress(sid, 3, 1));

        bus.Execute(wb.Id, new SortCommand(sid, range, sortByColOffset: 0, ascending: true));
        bus.Undo(wb.Id);

        var redo = bus.Redo(wb.Id);

        redo.Success.Should().BeTrue();
        sheet.GetValue(new CellAddress(sid, 1, 1)).Should().Be(new NumberValue(1));
        sheet.GetValue(new CellAddress(sid, 2, 1)).Should().Be(new NumberValue(2));
        sheet.GetValue(new CellAddress(sid, 3, 1)).Should().Be(new NumberValue(3));

        bus.Undo(wb.Id);

        sheet.GetValue(new CellAddress(sid, 1, 1)).Should().Be(new NumberValue(3));
        sheet.GetValue(new CellAddress(sid, 2, 1)).Should().Be(new NumberValue(1));
        sheet.GetValue(new CellAddress(sid, 3, 1)).Should().Be(new NumberValue(2));
    }

    [Fact]
    public void Sort_MovesCommentsWithCellsAndUndoRestores()
    {
        var (wb, sheet, ctx) = MakeContext();
        var sid = sheet.Id;
        var a1 = new CellAddress(sid, 1, 1);
        var a2 = new CellAddress(sid, 2, 1);

        sheet.SetCell(a1, new NumberValue(3));
        sheet.SetCell(a2, new NumberValue(1));
        sheet.Comments[a1] = "three";
        sheet.Comments[a2] = "one";

        var range = new GridRange(a1, a2);
        var cmd = new SortCommand(sid, range, sortByColOffset: 0, ascending: true);

        cmd.Apply(ctx);

        sheet.Comments[a1].Should().Be("one");
        sheet.Comments[a2].Should().Be("three");

        cmd.Revert(ctx);

        sheet.Comments[a1].Should().Be("three");
        sheet.Comments[a2].Should().Be("one");
    }

    [Fact]
    public void Sort_MovesThreadedCommentsWithCellsAndUndoRestores()
    {
        var (wb, sheet, ctx) = MakeContext();
        var sid = sheet.Id;
        var a1 = new CellAddress(sid, 1, 1);
        var a2 = new CellAddress(sid, 2, 1);

        sheet.SetCell(a1, new NumberValue(3));
        sheet.SetCell(a2, new NumberValue(1));
        sheet.ThreadedComments[a1] = new ThreadedComment("three", "Quinn");
        sheet.ThreadedComments[a2] = new ThreadedComment("one", "Codex");

        var range = new GridRange(a1, a2);
        var cmd = new SortCommand(sid, range, sortByColOffset: 0, ascending: true);

        cmd.Apply(ctx);

        sheet.ThreadedComments[a1].Should().Be(new ThreadedComment("one", "Codex"));
        sheet.ThreadedComments[a2].Should().Be(new ThreadedComment("three", "Quinn"));

        cmd.Revert(ctx);

        sheet.ThreadedComments[a1].Should().Be(new ThreadedComment("three", "Quinn"));
        sheet.ThreadedComments[a2].Should().Be(new ThreadedComment("one", "Codex"));
    }

    [Fact]
    public void Sort_LeavesSetRowHeightsOnTheirRowsAndUndoRestores()
    {
        // Excel keeps a height the user set on its row number when it sorts; only auto-fitted
        // heights follow the contents (RowHeightsThroughSortTests in Core.IO covers those).
        var (wb, sheet, ctx) = MakeContext();
        var sid = sheet.Id;

        sheet.SetCell(new CellAddress(sid, 1, 1), new NumberValue(3));
        sheet.SetCell(new CellAddress(sid, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sid, 3, 1), new NumberValue(2));
        sheet.RowHeights[1] = 30;
        sheet.RowHeights[2] = 50;
        sheet.RowHeights[3] = 40;

        var range = new GridRange(
            new CellAddress(sid, 1, 1),
            new CellAddress(sid, 3, 1));
        var cmd = new SortCommand(sid, range, sortByColOffset: 0, ascending: true);

        cmd.Apply(ctx);

        sheet.GetCell(new CellAddress(sid, 1, 1))!.Value.Should().Be(new NumberValue(1));
        sheet.RowHeights[1].Should().Be(30);
        sheet.RowHeights[2].Should().Be(50);
        sheet.RowHeights[3].Should().Be(40);

        cmd.Revert(ctx);

        sheet.GetCell(new CellAddress(sid, 1, 1))!.Value.Should().Be(new NumberValue(3));
        sheet.RowHeights[1].Should().Be(30);
        sheet.RowHeights[2].Should().Be(50);
        sheet.RowHeights[3].Should().Be(40);
    }

    [Fact]
    public void Sort_PinsManualHiddenRowsAndUndoRestores()
    {
        var (wb, sheet, ctx) = MakeContext();
        var sid = sheet.Id;

        sheet.SetCell(new CellAddress(sid, 1, 1), new NumberValue(3));
        sheet.SetCell(new CellAddress(sid, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sid, 3, 1), new NumberValue(2));
        sheet.HiddenRows.Add(2);

        var range = new GridRange(
            new CellAddress(sid, 1, 1),
            new CellAddress(sid, 3, 1));
        var cmd = new SortCommand(sid, range, sortByColOffset: 0, ascending: true);

        cmd.Apply(ctx);

        sheet.HiddenRows.Should().BeEquivalentTo(new[] { 2u });
        sheet.GetValue(1, 1).Should().Be(new NumberValue(2));
        sheet.GetValue(2, 1).Should().Be(new NumberValue(1));
        sheet.GetValue(3, 1).Should().Be(new NumberValue(3));

        cmd.Revert(ctx);

        sheet.HiddenRows.Should().BeEquivalentTo(new[] { 2u });
        sheet.GetValue(1, 1).Should().Be(new NumberValue(3));
        sheet.GetValue(3, 1).Should().Be(new NumberValue(2));
    }

    // ── Filter tests ──────────────────────────────────────────────────────────

    [Fact]
    public void Sort_MultiColumn_RevertRestoresAllColumns()
    {
        var (wb, sheet, ctx) = MakeContext();
        var sid = sheet.Id;

        // Row 1: A1="X", B1="Y"
        // Row 2: A2="A", B2="2"
        // Row 3: A3="B", B3="1"
        sheet.SetCell(new CellAddress(sid, 1, 1), new TextValue("X"));
        sheet.SetCell(new CellAddress(sid, 1, 2), new TextValue("Y"));
        sheet.SetCell(new CellAddress(sid, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sid, 2, 2), new TextValue("2"));
        sheet.SetCell(new CellAddress(sid, 3, 1), new TextValue("B"));
        sheet.SetCell(new CellAddress(sid, 3, 2), new TextValue("1"));

        var range = new GridRange(
            new CellAddress(sid, 1, 1),
            new CellAddress(sid, 3, 2));

        var cmd = new SortCommand(sid, range, sortByColOffset: 0, ascending: true);
        cmd.Apply(ctx);

        // After ascending sort by col A: [A,2], [B,1], [X,Y]
        sheet.GetValue(new CellAddress(sid, 1, 1)).Should().Be(new TextValue("A"));
        sheet.GetValue(new CellAddress(sid, 1, 2)).Should().Be(new TextValue("2"));
        sheet.GetValue(new CellAddress(sid, 2, 1)).Should().Be(new TextValue("B"));
        sheet.GetValue(new CellAddress(sid, 2, 2)).Should().Be(new TextValue("1"));
        sheet.GetValue(new CellAddress(sid, 3, 1)).Should().Be(new TextValue("X"));
        sheet.GetValue(new CellAddress(sid, 3, 2)).Should().Be(new TextValue("Y"));

        // Revert: original order restored in BOTH columns
        cmd.Revert(ctx);

        sheet.GetValue(new CellAddress(sid, 1, 1)).Should().Be(new TextValue("X"));
        sheet.GetValue(new CellAddress(sid, 1, 2)).Should().Be(new TextValue("Y"));
        sheet.GetValue(new CellAddress(sid, 2, 1)).Should().Be(new TextValue("A"));
        sheet.GetValue(new CellAddress(sid, 2, 2)).Should().Be(new TextValue("2"));
        sheet.GetValue(new CellAddress(sid, 3, 1)).Should().Be(new TextValue("B"));
        sheet.GetValue(new CellAddress(sid, 3, 2)).Should().Be(new TextValue("1"));
    }
}
