using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class PasteSpecialProtectionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void FullPasteRequiresFormatCellsPermission(bool transpose, bool allowFormatting)
    {
        var (workbook, sheet, source, destination, sourceStyle, destinationStyle) = CreateProtectedSheet(allowFormatting);
        var ctx = new TestCommandContext(workbook);
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(source, source),
            [(source, sheet.GetCell(source)!.Clone())], destination, PasteCellsMode.All,
            new PasteSpecialOptions(Transpose: transpose, SkipBlanks: true));

        var outcome = command.Apply(ctx);

        outcome.Success.Should().Be(allowFormatting);
        sheet.GetCell(destination)!.StyleId.Should().Be(allowFormatting ? sourceStyle : destinationStyle);
        sheet.GetValue(destination).Should().Be(new NumberValue(allowFormatting ? 3 : 10));
        if (allowFormatting)
        {
            command.Revert(ctx);
            sheet.GetCell(destination)!.StyleId.Should().Be(destinationStyle);
            sheet.GetValue(destination).Should().Be(new NumberValue(10));
        }
    }

    [Theory]
    [InlineData(PasteCellsMode.Values)]
    [InlineData(PasteCellsMode.Formulas)]
    public void ValueOrFormulaPasteRetainsUnlockedDestinationStyleWithoutFormatPermission(PasteCellsMode mode)
    {
        var (workbook, sheet, source, destination, _, destinationStyle) = CreateProtectedSheet(false);
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(source, source),
            [(source, sheet.GetCell(source)!.Clone())], destination, mode,
            new PasteSpecialOptions(Transpose: true, SkipBlanks: true));

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.GetValue(destination).Should().Be(new NumberValue(3));
        sheet.GetCell(destination)!.StyleId.Should().Be(destinationStyle);
        sheet.GetCell(destination)!.FormulaText.Should().Be(mode == PasteCellsMode.Formulas ? "1+2" : null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NumberFormatPasteRequiresPermissionEvenWithArithmetic(bool arithmetic)
    {
        var (workbook, sheet, source, destination, _, destinationStyle) = CreateProtectedSheet(false);
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(source, source),
            [(source, sheet.GetCell(source)!.Clone())], destination, PasteCellsMode.All,
            new PasteSpecialOptions(Operation: arithmetic ? PasteSpecialOperation.Add : PasteSpecialOperation.None,
                ContentKind: PasteSpecialContentKind.ValuesAndNumberFormats));

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeFalse();
        sheet.GetValue(destination).Should().Be(new NumberValue(10));
        sheet.GetCell(destination)!.StyleId.Should().Be(destinationStyle);
    }

    [Fact]
    public void FullPasteRequiresPermissionEvenWhenStylesMatch()
    {
        var (workbook, sheet, source, destination, _, destinationStyle) = CreateProtectedSheet(false);
        sheet.GetCell(source)!.StyleId = destinationStyle;
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(source, source),
            [(source, sheet.GetCell(source)!.Clone())], destination, PasteCellsMode.All,
            new PasteSpecialOptions(Transpose: true));

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeFalse();
        sheet.GetValue(destination).Should().Be(new NumberValue(10));
    }

    [Fact]
    public void FormatPermissionDoesNotAllowPastingIntoLockedCells()
    {
        var (workbook, sheet, source, destination, _, _) = CreateProtectedSheet(true);
        sheet.GetCell(destination)!.StyleId = StyleId.Default;
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(source, source),
            [(source, sheet.GetCell(source)!.Clone())], destination, PasteCellsMode.All,
            new PasteSpecialOptions(Transpose: true));

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeFalse();
        sheet.GetValue(destination).Should().Be(new NumberValue(10));
    }

    private static (Workbook Workbook, Sheet Sheet, CellAddress Source, CellAddress Destination,
        StyleId SourceStyle, StyleId DestinationStyle) CreateProtectedSheet(bool allowFormatting)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var source = new CellAddress(sheet.Id, 1, 1);
        var destination = new CellAddress(sheet.Id, 3, 3);
        var sourceStyle = workbook.RegisterStyle(new CellStyle { Bold = true, NumberFormat = "0.00" });
        var destinationStyle = workbook.RegisterStyle(new CellStyle { Locked = false, Italic = true });
        var sourceCell = Cell.FromFormula("1+2");
        sourceCell.Value = new NumberValue(3);
        sourceCell.StyleId = sourceStyle;
        sheet.SetCell(source, sourceCell);
        var destinationCell = Cell.FromValue(new NumberValue(10));
        destinationCell.StyleId = destinationStyle;
        sheet.SetCell(destination, destinationCell);
        if (allowFormatting)
            sheet.ProtectionPermissions.Add(SheetProtectionPermission.FormatCells);
        sheet.IsProtected = true;
        return (workbook, sheet, source, destination, sourceStyle, destinationStyle);
    }
}
