using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

public sealed class PasteValuesOperationErrorTests
{
    [Fact]
    public void ValuesWithoutOperation_PastesErrorNormally()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var source = new CellAddress(sheet.Id, 1, 1);
        var destination = new CellAddress(sheet.Id, 2, 1);
        var sourceCell = Cell.FromValue(ErrorValue.NA);
        sheet.SetCell(source, sourceCell);
        sheet.SetCell(destination, Cell.FromValue(new NumberValue(10)));

        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(source, source), [(source, sourceCell.Clone())],
            destination, PasteCellsMode.Values, new PasteSpecialOptions());

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.GetValue(destination).Should().Be(ErrorValue.NA);
    }

    [Theory]
    [InlineData(PasteSpecialOperation.Add)]
    [InlineData(PasteSpecialOperation.Subtract)]
    [InlineData(PasteSpecialOperation.Multiply)]
    [InlineData(PasteSpecialOperation.Divide)]
    public void ValuesOperation_SkipsErrorResultWithoutReplacingDestination(PasteSpecialOperation operation)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var source = new CellAddress(sheet.Id, 1, 1);
        var destination = new CellAddress(sheet.Id, 2, 1);
        var sourceCell = Cell.FromValue(ErrorValue.NA);
        sourceCell.FormulaText = "NA()";
        sheet.SetCell(source, sourceCell);
        var destinationCell = Cell.FromValue(new NumberValue(10));
        destinationCell.FormulaText = "5+5";
        sheet.SetCell(destination, destinationCell);

        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(source, source), [(source, sourceCell.Clone())],
            destination, PasteCellsMode.Values, new PasteSpecialOptions(Operation: operation));

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.GetValue(destination).Should().Be(new NumberValue(10));
        sheet.GetCell(destination)!.FormulaText.Should().Be("5+5");
    }

    [Fact]
    public void TiledValuesOperation_SkipsErrorsButCombinesNumbers()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b1 = new CellAddress(sheet.Id, 1, 2);
        var a2 = new CellAddress(sheet.Id, 2, 1);
        var b2 = new CellAddress(sheet.Id, 2, 2);
        var a3 = new CellAddress(sheet.Id, 3, 1);
        var b3 = new CellAddress(sheet.Id, 3, 2);
        var error = Cell.FromValue(ErrorValue.NA);
        var number = Cell.FromValue(new NumberValue(2));
        sheet.SetCell(a1, error);
        sheet.SetCell(b1, number);
        foreach (var address in new[] { a2, b2, a3, b3 })
            sheet.SetCell(address, Cell.FromValue(new NumberValue(10)));

        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(a1, b1), [(a1, error.Clone()), (b1, number.Clone())],
            new GridRange(a2, b3), PasteCellsMode.Values, new PasteSpecialOptions(Operation: PasteSpecialOperation.Add));

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.GetValue(a2).Should().Be(new NumberValue(10));
        sheet.GetValue(a3).Should().Be(new NumberValue(10));
        sheet.GetValue(b2).Should().Be(new NumberValue(12));
        sheet.GetValue(b3).Should().Be(new NumberValue(12));
    }
}
