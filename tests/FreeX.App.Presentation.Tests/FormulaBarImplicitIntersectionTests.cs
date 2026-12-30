using FluentAssertions;
using FreeX.App.Presentation;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests;

/// <summary>
/// A plain formula read from a file is evaluated with implicit intersection. Excel's formula bar
/// shows the @ that keeps it so (checked in Excel: =@UNIQUE(A1:A3), =LEN(@A1:A3), =@Name1 for a
/// name over A1:A3, =Name2 for a name over A1), so editing it and entering it again keeps its result.
/// </summary>
public sealed class FormulaBarImplicitIntersectionTests
{
    [Theory]
    [InlineData("UNIQUE(A1:A3)", "=@UNIQUE(A1:A3)")]
    [InlineData("LEN(A1:A3)", "=LEN(@A1:A3)")]
    [InlineData("SUM(A1:A3)", "=SUM(A1:A3)")]
    [InlineData("Name1+1", "=@Name1+1")]
    [InlineData("Name2*2", "=Name2*2")]
    [InlineData("OFFSET(Name2,1,1)", "=OFFSET(Name2,1,1)")]
    [InlineData("OFFSET(Name1,1,1)", "=@OFFSET(Name1,1,1)")]
    public void AFormulaFromAFile_ShowsExcelsAts(string formula, string shown)
    {
        var (workbook, sheet, address) = Setup();
        var cell = Cell.FromFormula(formula);
        cell.ArrayMode = FormulaArrayMode.Implicit;

        SpreadsheetDisplayFormatter.FormatFormulaBarText(cell, address, false, sheet, workbook).Should().Be(shown);
    }

    [Fact]
    public void AFormulaEnteredInFreeX_OrALegacyArrayFormula_IsShownAsWritten()
    {
        var (workbook, sheet, address) = Setup();
        var dynamic = Cell.FromFormula("UNIQUE(A1:A3)");
        var legacyArray = Cell.FromFormula("LEN(A1:A3)");
        legacyArray.ArrayMode = FormulaArrayMode.Implicit;
        legacyArray.LegacyArrayRows = 3;
        legacyArray.LegacyArrayCols = 1;

        SpreadsheetDisplayFormatter.FormatFormulaBarText(dynamic, address, false, sheet, workbook).Should().Be("=UNIQUE(A1:A3)");
        SpreadsheetDisplayFormatter.FormatFormulaBarText(legacyArray, address, false, sheet, workbook).Should().Be("=LEN(A1:A3)");
    }

    [Fact]
    public void InR1C1_TheAtsAreKept()
    {
        var (workbook, sheet, address) = Setup();
        var cell = Cell.FromFormula("LEN(A1:A3)");
        cell.ArrayMode = FormulaArrayMode.Implicit;

        SpreadsheetDisplayFormatter.FormatFormulaBarText(cell, address, true, sheet, workbook).Should().Be("=LEN(@R[-19]C[-7]:R[-17]C[-7])");
    }

    private static (Workbook Workbook, Sheet Sheet, CellAddress Address) Setup()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.DefineNamedRange("Name1", new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 1)));
        workbook.DefineNamedRange("Name2", new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1)));
        return (workbook, sheet, new CellAddress(sheet.Id, 20, 8));
    }
}
