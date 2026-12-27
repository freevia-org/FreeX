using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>
/// Excel makes a column a calculated column when a table is created over it and every data-body
/// cell holds the same relative formula, so a row inserted into the table gets the formula too.
/// </summary>
public sealed class CreateStructuredTableCalculatedColumnTests
{
    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }

    private static (Workbook Workbook, Sheet Sheet) Seed()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new TextValue("Qty")));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), Cell.FromValue(new TextValue("Price")));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), Cell.FromValue(new TextValue("Total")));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 4), Cell.FromValue(new TextValue("Mixed")));
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), Cell.FromValue(new NumberValue(row)));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), Cell.FromValue(new NumberValue(2)));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), Cell.FromFormula($"A{row}*B{row}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 4), Cell.FromFormula(row == 3 ? "A3+1" : $"A{row}*2"));
        }

        return (workbook, sheet);
    }

    [Fact]
    public void ConsistentFormulaColumn_BecomesCalculatedColumn_AndFillsInsertedRows()
    {
        var (workbook, sheet) = Seed();
        var ctx = new TestCommandContext(workbook);
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 4));

        new CreateStructuredTableCommand(sheet.Id, range).Apply(ctx).Success.Should().BeTrue();
        var table = sheet.StructuredTables.Single();

        table.Columns[2].CalculatedColumnFormula.Should().Be("A2*B2");
        table.Columns[3].CalculatedColumnFormula.Should().BeNull("the Mixed column's formulas differ");
        table.Columns[0].CalculatedColumnFormula.Should().BeNull();

        new InsertTableRowsCommand(sheet.Id, table.Id, 1, 1).Apply(ctx).Success.Should().BeTrue();

        sheet.GetCell(3, 3)!.FormulaText.Should().Be("A3*B3");
        sheet.GetCell(3, 4).Should().BeNull();
    }
}
