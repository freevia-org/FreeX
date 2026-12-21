using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class StructuredTableCalculatedColumnExceptionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EditingOrdinaryRowWithAnotherException_DoesNotPropagateOrReplaceColumnFormula(bool blank)
    {
        var (sheet, table, context) = CreateTable();
        var exception = new CellAddress(sheet.Id, 4, 2);
        if (blank)
            sheet.ClearCell(4, 2);
        else
            sheet.SetCell(exception, new NumberValue(99));

        var edit = EditCellsCommand.ForFormula(sheet.Id, new CellAddress(sheet.Id, 3, 2), "A3*3");
        edit.Apply(context).Success.Should().BeTrue();
        sheet.GetCell(2, 2)!.FormulaText.Should().Be("A2*2");
        sheet.GetCell(3, 2)!.FormulaText.Should().Be("A3*3");
        sheet.GetCell(5, 2)!.FormulaText.Should().Be("A5*2");
        sheet.GetValue(4, 2).Should().Be(blank ? BlankValue.Instance : new NumberValue(99));
        table.Columns[1].CalculatedColumnFormula.Should().Be("A2*2");

        edit.Revert(context);
        sheet.GetCell(3, 2)!.FormulaText.Should().Be("A3*2");
    }

    [Fact]
    public void EditingTheOnlyException_PropagatesWhenAllOtherRowsMatchTheColumnFormula()
    {
        var (sheet, table, context) = CreateTable();
        sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(99));

        var edit = EditCellsCommand.ForFormula(sheet.Id, new CellAddress(sheet.Id, 4, 2), "A4*3");
        edit.Apply(context).Success.Should().BeTrue();
        for (uint row = 2; row <= 5; row++)
            sheet.GetCell(row, 2)!.FormulaText.Should().Be($"A{row}*3");
        table.Columns[1].CalculatedColumnFormula.Should().Be("A2*3");

        edit.Revert(context);
        sheet.GetValue(4, 2).Should().Be(new NumberValue(99));
        sheet.GetCell(2, 2)!.FormulaText.Should().Be("A2*2");
        table.Columns[1].CalculatedColumnFormula.Should().Be("A2*2");
    }

    private static (Sheet Sheet, StructuredTableModel Table, ICommandContext Context) CreateTable()
    {
        var workbook = new Workbook("Calculated column");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Input"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Result"));
        for (uint row = 2; row <= 5; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), Cell.FromFormula($"A{row}*2"));
        }

        var table = new StructuredTableModel
        {
            Id = 1, Name = "Table1", DisplayName = "Table1",
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 2)),
            Columns = { new(1, "Input"), new(2, "Result", CalculatedColumnFormula: "A2*2") }
        };
        sheet.StructuredTables.Add(table);
        return (sheet, table, new TestCommandContext(workbook));
    }
}
