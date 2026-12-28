using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class TiledPasteSpecialFormulaTests
{
    [Theory]
    [InlineData(PasteCellsMode.All, "(F4)+(E4*2)", "(F5)+(E5*2)")]
    [InlineData(PasteCellsMode.Values, "(F4)+20", "(F5)+20")]
    public void AddAcrossTiles_PreservesDestinationAndTranslatesOnlyFormulaPasteSource(
        PasteCellsMode mode, string firstFormula, string secondFormula)
    {
        var workbook = new Workbook("TiledPaste");
        var sheet = workbook.AddSheet("Sheet1");
        CellAddress At(uint row, uint col) => new(sheet.Id, row, col);
        sheet.SetFormula(At(1, 1), "B1*2");
        sheet.GetCell(At(1, 1))!.Value = new NumberValue(20);
        sheet.SetFormula(At(4, 4), "F4");
        sheet.SetFormula(At(5, 4), "F5");

        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(At(1, 1), At(1, 1)),
            [(At(1, 1), sheet.GetCell(At(1, 1))!)],
            new GridRange(At(4, 4), At(5, 4)), mode,
            new PasteSpecialOptions(Operation: PasteSpecialOperation.Add));

        command.Apply(new TestContext(workbook)).Success.Should().BeTrue();
        sheet.GetCell(At(4, 4))!.FormulaText.Should().Be(firstFormula);
        sheet.GetCell(At(5, 4))!.FormulaText.Should().Be(secondFormula);
        sheet.GetCell(At(1, 1))!.FormulaText.Should().Be("B1*2");
    }

    [Fact]
    public void TransposedAddAcrossTiles_UsesEachTileAnchorForSourceReferences()
    {
        var workbook = new Workbook("TransposedTiledPaste");
        var sheet = workbook.AddSheet("Sheet1");
        CellAddress At(uint row, uint col) => new(sheet.Id, row, col);
        sheet.SetFormula(At(1, 1), "A3*2");
        sheet.GetCell(At(1, 1))!.Value = new NumberValue(20);
        sheet.SetCell(At(1, 2), new NumberValue(3));
        sheet.SetFormula(At(4, 4), "H4");
        sheet.SetFormula(At(6, 4), "H6");

        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(At(1, 1), At(1, 2)),
            [(At(1, 1), sheet.GetCell(At(1, 1))!), (At(1, 2), sheet.GetCell(At(1, 2))!)],
            new GridRange(At(4, 4), At(7, 4)), PasteCellsMode.All,
            new PasteSpecialOptions(Transpose: true, Operation: PasteSpecialOperation.Add));

        command.Apply(new TestContext(workbook)).Success.Should().BeTrue();
        sheet.GetCell(At(4, 4))!.FormulaText.Should().Be("(H4)+(F4*2)");
        sheet.GetCell(At(6, 4))!.FormulaText.Should().Be("(H6)+(F6*2)");
    }

    private sealed class TestContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException();
    }
}
