using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

public sealed class ExcelParityExternalPasteFormulaTests
{
    [Theory]
    [InlineData(PasteSpecialOperation.Add, "+", 9)]
    [InlineData(PasteSpecialOperation.Subtract, "-", 1)]
    [InlineData(PasteSpecialOperation.Multiply, "*", 20)]
    [InlineData(PasteSpecialOperation.Divide, "/", 1.25)]
    public void ExternalNumericArithmetic_KeepsDestinationFormulaLive(
        PasteSpecialOperation operation, string symbol, double expected)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var address = new CellAddress(sheet.Id, 1, 1);
        var original = Cell.FromFormula("2+3");
        original.Value = new NumberValue(5);
        sheet.SetCell(address, original);

        var command = PasteCommandFactory.CreateExternalTextPasteCommand(
            sheet.Id, new GridRange(address, address), [["4"]], preserveText: true,
            new PasteSpecialOptions(Operation: operation));

        command.Apply(context).Success.Should().BeTrue();
        sheet.GetCell(address)!.FormulaText.Should().Be($"(2+3){symbol}4");
        sheet.GetValue(address).Should().Be(new NumberValue(expected));

        command.Revert(context);
        sheet.GetCell(address)!.FormulaText.Should().Be("2+3");
        sheet.GetValue(address).Should().Be(new NumberValue(5));
    }

    [Fact]
    public void ExternalNonNumericArithmetic_LeavesDestinationFormulaUntouched()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var address = new CellAddress(sheet.Id, 1, 1);
        var original = Cell.FromFormula("2+3");
        original.Value = new NumberValue(5);
        sheet.SetCell(address, original);

        var command = PasteCommandFactory.CreateExternalTextPasteCommand(
            sheet.Id, new GridRange(address, address), [["text"]], preserveText: true,
            new PasteSpecialOptions(Operation: PasteSpecialOperation.Add));

        command.Apply(context).Success.Should().BeTrue();
        sheet.GetCell(address)!.FormulaText.Should().Be("2+3");
        sheet.GetValue(address).Should().Be(new NumberValue(5));
    }
}
