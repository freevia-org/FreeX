using FluentAssertions;
using FreeX.App.Presentation;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

/// <summary>
/// A plain formula from a file, entered again as the formula bar shows it, keeps its result and
/// does not spill, as in Excel. Shown without its @, =UNIQUE(A1:A3) in row 2 would spill its
/// three values instead of showing the one in its own row.
/// </summary>
public sealed class LegacyFormulaEnteredAgainTests
{
    [Theory]
    [InlineData("UNIQUE(A1:A3)")]
    [InlineData("A1:A3")]
    [InlineData("A1:A3+1")]
    [InlineData("A1:A3%")]
    [InlineData("LEN(A1:A3)")]
    [InlineData("IF(B2>0,A1:A3,0)")]
    [InlineData("INDEX(A1:A3,0)")]
    [InlineData("ROW(A5:A9)")]
    [InlineData("COUNTIF(A1:A3,A1:A3)")]
    [InlineData("VLOOKUP(A1:A3,A1:B3,2,0)")]
    [InlineData("SUMIF(C1:C3,{\"x\",\"y\"},A1:A3)")]
    [InlineData("TRANSPOSE(A1:A3)")]
    [InlineData("SUM(A1:A3*2)")]
    [InlineData("CHOOSE(1,A1:A3)")]
    [InlineData("MMULT(A1:A3,1)")]
    [InlineData("FREQUENCY(A1:A3,B1:B3)")]
    public void EnteringTheShownFormulaAgain_KeepsItsResult_WithoutSpilling(string formula)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        double[] values = [10, 20, 30];
        string[] keys = ["y", "x", "y"];
        for (uint row = 1; row <= 3; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(values[row - 1]));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new TextValue(keys[row - 1]));
        }

        var legacyAddress = new CellAddress(sheet.Id, 2, 5);
        var legacy = Cell.FromFormula(formula);
        legacy.ArrayMode = FormulaArrayMode.Implicit;
        sheet.SetCell(legacyAddress, legacy);

        var shown = SpreadsheetDisplayFormatter.FormatFormulaBarText(legacy, legacyAddress, false, sheet, workbook);
        var enteredAddress = new CellAddress(sheet.Id, 2, 7);
        sheet.SetCell(enteredAddress, Cell.FromFormula(shown[1..]));

        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

        sheet.GetCell(enteredAddress)!.Value.Should().Be(sheet.GetCell(legacyAddress)!.Value, shown);
        if (ExcelValues.TryGetValue(formula, out var excel))
            sheet.GetCell(legacyAddress)!.Value.Should().Be(new NumberValue(excel), formula);
        sheet.GetCell(new CellAddress(sheet.Id, 3, 7))?.Value.Should().BeNull(shown);
        sheet.GetCell(new CellAddress(sheet.Id, 2, 8))?.Value.Should().BeNull(shown);
    }

    private static readonly Dictionary<string, double> ExcelValues = new()
    {
        ["TRANSPOSE(A1:A3)"] = 20,
        ["IF(B2>0,A1:A3,0)"] = 20,
        ["CHOOSE(1,A1:A3)"] = 20,
        ["MMULT(A1:A3,1)"] = 10,
        ["FREQUENCY(A1:A3,B1:B3)"] = 0,
    };
}
