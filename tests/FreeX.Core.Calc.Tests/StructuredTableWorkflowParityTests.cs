using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>
/// Multi-step table workflows compared with Excel: typing over a cell that already holds content
/// just below a table replaces it without growing the table; typing into an empty cell there does.
/// </summary>
public sealed class StructuredTableWorkflowParityTests
{
    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }

    private static (Workbook Workbook, Sheet Sheet, TestCommandContext Ctx) SeedTable()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new TextValue("Item")));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), Cell.FromValue(new TextValue("Qty")));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), Cell.FromValue(new TextValue("Pear")));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), Cell.FromValue(new NumberValue(3)));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), Cell.FromValue(new TextValue("Fig")));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), Cell.FromValue(new NumberValue(7)));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), Cell.FromValue(new TextValue("Total")));
        var ctx = new TestCommandContext(workbook);
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2));
        new CreateStructuredTableCommand(sheet.Id, range).Apply(ctx).Success.Should().BeTrue();
        return (workbook, sheet, ctx);
    }

    [Fact]
    public void TypingOverContentBelowTable_DoesNotGrowTheTable()
    {
        var (_, sheet, ctx) = SeedTable();

        new EditCellsCommand(sheet.Id, new CellAddress(sheet.Id, 4, 1), new TextValue("Kiwi")).Apply(ctx).Success.Should().BeTrue();

        sheet.StructuredTables.Single().Range.End.Row.Should().Be(3u);
        sheet.GetCell(4, 1)!.Value.Should().Be(new TextValue("Kiwi"));
    }

    [Fact]
    public void TypingIntoEmptyCellOfANonEmptyRowBelowTable_DoesNotGrowTheTable()
    {
        var (_, sheet, ctx) = SeedTable();

        // Row 4 holds "Total" in A4, so an entry in B4 fills that row in rather than adding a table row.
        new EditCellsCommand(sheet.Id, new CellAddress(sheet.Id, 4, 2), new NumberValue(5)).Apply(ctx).Success.Should().BeTrue();

        sheet.StructuredTables.Single().Range.End.Row.Should().Be(3u);
    }

    [Fact]
    public void TypingIntoEmptyRowBelowTable_GrowsTheTable()
    {
        var (_, sheet, ctx) = SeedTable();
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), Cell.FromValue(BlankValue.Instance));

        new EditCellsCommand(sheet.Id, new CellAddress(sheet.Id, 4, 2), new NumberValue(5)).Apply(ctx).Success.Should().BeTrue();

        sheet.StructuredTables.Single().Range.End.Row.Should().Be(4u);
    }

    [Fact]
    public void ChartDrawnFromTable_GrowsWhenTheTableGainsARow_AndUndoShrinksIt()
    {
        var (_, sheet, ctx) = SeedTable();
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), Cell.FromValue(BlankValue.Instance));
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)),
        };
        sheet.Charts.Add(chart);

        var edit = new EditCellsCommand(sheet.Id, new CellAddress(sheet.Id, 4, 1), new TextValue("Kiwi"));
        edit.Apply(ctx).Success.Should().BeTrue();

        sheet.StructuredTables.Single().Range.End.Row.Should().Be(4u);
        chart.DataRange.End.Row.Should().Be(4u);

        edit.Revert(ctx);
        chart.DataRange.End.Row.Should().Be(3u);
    }
}
