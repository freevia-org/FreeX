using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class CrossWorkbookPasteSpecialStyleTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void TransposeOrSkipBlanksCopiesTheSourceStyleAcrossWorkbooks(bool transpose, bool skipBlanks)
    {
        var sourceWorkbook = new Workbook("source");
        var sourceSheet = sourceWorkbook.AddSheet("Source");
        var source = new CellAddress(sourceSheet.Id, 1, 1);
        var sourceCell = Cell.FromValue(new NumberValue(5));
        sourceCell.StyleId = sourceWorkbook.RegisterStyle(new CellStyle { Bold = true });
        sourceSheet.SetCell(source, sourceCell);

        var destinationWorkbook = new Workbook("destination");
        var destinationSheet = destinationWorkbook.AddSheet("Destination");
        var unrelated = destinationWorkbook.RegisterStyle(new CellStyle { Italic = true });
        unrelated.Should().Be(sourceCell.StyleId);
        var destination = new CellAddress(destinationSheet.Id, 3, 1);
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            destinationWorkbook, destinationSheet.Id, new GridRange(source, source),
            [(source, sourceCell.Clone())], new GridRange(destination, destination), PasteCellsMode.All,
            new PasteSpecialOptions(Transpose: transpose, SkipBlanks: skipBlanks),
            sourceSheetOverride: sourceSheet, sourceWorkbookOverride: sourceWorkbook);

        command.Apply(new TestCommandContext(destinationWorkbook)).Success.Should().BeTrue();
        var style = destinationWorkbook.GetStyle(destinationSheet.GetCell(destination)!.StyleId);
        style.Bold.Should().BeTrue();
        style.Italic.Should().BeFalse();
    }

    [Theory]
    [InlineData(false, PasteCellsMode.All, PasteSpecialContentKind.ValuesAndNumberFormats, PasteSpecialOperation.None)]
    [InlineData(true, PasteCellsMode.All, PasteSpecialContentKind.ValuesAndNumberFormats, PasteSpecialOperation.None)]
    [InlineData(false, PasteCellsMode.All, PasteSpecialContentKind.FormulasAndNumberFormats, PasteSpecialOperation.None)]
    [InlineData(true, PasteCellsMode.All, PasteSpecialContentKind.FormulasAndNumberFormats, PasteSpecialOperation.None)]
    [InlineData(false, PasteCellsMode.All, PasteSpecialContentKind.Default, PasteSpecialOperation.Add)]
    [InlineData(true, PasteCellsMode.All, PasteSpecialContentKind.Default, PasteSpecialOperation.Add)]
    [InlineData(false, PasteCellsMode.Formats, PasteSpecialContentKind.Default, PasteSpecialOperation.None)]
    [InlineData(true, PasteCellsMode.Formats, PasteSpecialContentKind.Default, PasteSpecialOperation.None)]
    public void PasteSpecialUsesSourceWorkbookStyleRatherThanItsIndexInTheDestination(
        bool tiled, PasteCellsMode mode, PasteSpecialContentKind kind, PasteSpecialOperation operation)
    {
        var sourceWorkbook = new Workbook("source");
        var sourceSheet = sourceWorkbook.AddSheet("Source");
        var source = new CellAddress(sourceSheet.Id, 1, 1);
        var sourceStyle = sourceWorkbook.RegisterStyle(new CellStyle { Bold = true, NumberFormat = "0.00%" });
        var sourceCell = Cell.FromValue(new NumberValue(5));
        sourceCell.StyleId = sourceStyle;
        sourceSheet.SetCell(source, sourceCell);

        var destinationWorkbook = new Workbook("destination");
        var destinationSheet = destinationWorkbook.AddSheet("Destination");
        // The same numeric style index describes a different style in this workbook.
        var unrelated = destinationWorkbook.RegisterStyle(new CellStyle { NumberFormat = "0.000" });
        unrelated.Should().Be(sourceStyle);
        var destinationStyle = destinationWorkbook.RegisterStyle(new CellStyle { Italic = true, NumberFormat = "General" });
        var first = new CellAddress(destinationSheet.Id, 3, 1);
        var last = new CellAddress(destinationSheet.Id, tiled ? 4u : 3u, 1);
        foreach (var address in tiled ? new[] { first, last } : new[] { first })
        {
            var cell = Cell.FromValue(new NumberValue(7));
            cell.StyleId = destinationStyle;
            destinationSheet.SetCell(address, cell);
        }

        var command = PasteCommandFactory.CreateInternalPasteCommand(
            destinationWorkbook, destinationSheet.Id, new GridRange(source, source),
            [(source, sourceCell.Clone())], new GridRange(first, last), mode,
            new PasteSpecialOptions(Operation: operation, ContentKind: kind),
            sourceSheetOverride: sourceSheet, sourceWorkbookOverride: sourceWorkbook);
        var context = new TestCommandContext(destinationWorkbook);
        command.Apply(context).Success.Should().BeTrue();

        foreach (var address in tiled ? new[] { first, last } : new[] { first })
        {
            var cell = destinationSheet.GetCell(address)!;
            var style = destinationWorkbook.GetStyle(cell.StyleId);
            style.NumberFormat.Should().Be("0.00%");
            style.Bold.Should().Be(kind == PasteSpecialContentKind.Default);
            style.Italic.Should().Be(kind != PasteSpecialContentKind.Default);
            cell.Value.Should().Be(new NumberValue(mode == PasteCellsMode.Formats ? 7 : operation == PasteSpecialOperation.Add ? 12 : 5));
        }

        command.Revert(context);
        destinationSheet.GetCell(first)!.StyleId.Should().Be(destinationStyle);
        destinationSheet.GetCell(first)!.Value.Should().Be(new NumberValue(7));
        sourceSheet.GetCell(source)!.StyleId.Should().Be(sourceStyle);
    }
}
