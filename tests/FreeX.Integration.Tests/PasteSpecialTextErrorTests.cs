using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

public sealed class PasteSpecialTextErrorTests
{
    [Theory]
    [InlineData(PasteSpecialOperation.Add)]
    [InlineData(PasteSpecialOperation.Subtract)]
    [InlineData(PasteSpecialOperation.Multiply)]
    [InlineData(PasteSpecialOperation.Divide)]
    public void ErrorSourceAndTextDestination_LeavesDestinationUntouched(PasteSpecialOperation operation)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var source = new CellAddress(sheet.Id, 1, 1);
        var destination = new CellAddress(sheet.Id, 1, 3);
        var sourceCell = Cell.FromValue(new ErrorValue("#N/A"));
        sheet.SetCell(source, sourceCell);
        var destinationCell = Cell.FromValue(new TextValue("abc"));
        destinationCell.StyleId = workbook.RegisterStyle(new CellStyle { Bold = true });
        sheet.SetCell(destination, destinationCell);

        var command = new PasteSpecialCellsCommand(sheet.Id, new GridRange(source, source),
            [(source, sourceCell.Clone())], destination, new PasteSpecialOptions(Operation: operation));
        var outcome = command.Apply(new TestCommandContext(workbook));

        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        outcome.AffectedCells.Should().NotContain(destination);
        sheet.GetValue(destination).Should().Be(new TextValue("abc"));
        sheet.GetCell(destination)!.StyleId.Should().Be(destinationCell.StyleId);
    }

    [Theory]
    [InlineData(PasteSpecialOperation.Add)]
    [InlineData(PasteSpecialOperation.Subtract)]
    [InlineData(PasteSpecialOperation.Multiply)]
    [InlineData(PasteSpecialOperation.Divide)]
    public void TextSourceAndErrorDestination_LeavesDestinationUntouched(PasteSpecialOperation operation)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var source = new CellAddress(sheet.Id, 1, 1);
        var destination = new CellAddress(sheet.Id, 1, 3);
        var sourceCell = Cell.FromValue(new TextValue("abc"));
        sheet.SetCell(source, sourceCell);
        var destinationCell = Cell.FromValue(new ErrorValue("#DIV/0!"));
        sheet.SetCell(destination, destinationCell);

        var command = new PasteSpecialCellsCommand(sheet.Id, new GridRange(source, source),
            [(source, sourceCell.Clone())], destination, new PasteSpecialOptions(Operation: operation));
        var outcome = command.Apply(new TestCommandContext(workbook));

        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        outcome.AffectedCells.Should().NotContain(destination);
        sheet.GetValue(destination).Should().Be(new ErrorValue("#DIV/0!"));
    }
}
