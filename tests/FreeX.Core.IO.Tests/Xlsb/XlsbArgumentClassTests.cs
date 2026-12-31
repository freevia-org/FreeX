using FluentAssertions;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests.Xlsb;

/// <summary>
/// The token classes of .xlsb formulas, which decide how Excel evaluates each reference and call.
/// The .xlsb writer gave every argument of an array formula the array class and every argument of
/// a function called by name the reference class, so Excel worked out {=SUM(ROW(B1:B3))} as
/// #VALUE! and showed SUM(TEXTBEFORE(B1:B3,",")) where the formula had an implicit intersection.
/// The expected tokens are those Excel 365 writes for the same formulas.
/// </summary>
public sealed class XlsbArgumentClassTests
{
    [Theory]
    [InlineData("MAX(LEN(B1:B3&\"xx\"))", "65000000000200000001c001c0170200780078000861200042010700")]
    [InlineData("SUMPRODUCT(B1:B3*2)", "65000000000200000001c001c01e0200054201e400")]
    [InlineData("IF(B1>0,B1:B3)", "640000000001c01e00000d1902110025000000000200000001c001c01908030042020100")]
    [InlineData("AVERAGE(IF(ISNUMBER(B1:B4),B1:B4))", "65000000000300000001c001c0618000190211002500000000030000000" + "1c001c0190803002202010042010500")]
    [InlineData("B1:B3", "45000000000200000001c001c0")]
    public void AnArrayFormula_HasTheClassesExcelWrites(string formula, string excel)
    {
        var compiled = XlsbFormulaCompiler.Compile(formula, new XlsbFormulaWorkbook(["Sheet1"]), XlsbFormulaKind.Array, 0);

        Convert.ToHexString(compiled.Tokens).Should().BeEquivalentTo(excel);
    }

    [Fact]
    public void AReferenceUnderAFunctionThatTakesAValue_IsAnArray_InAnArrayFormula()
    {
        // {=SUM(ROW(B1:B3))}: ROW's argument is a reference, and the call an array.
        var tokens = XlsbFormulaCompiler.Compile("SUM(ROW(B1:B3))", new XlsbFormulaWorkbook(["Sheet1"]), XlsbFormulaKind.Array, 0).Tokens;

        tokens[0].Should().Be(0x25); // B1:B3, reference
        tokens[13].Should().Be(0x62); // ROW, array
    }

    [Fact]
    public void ANewerFunctionsValueArgument_IsAValue_InAnOrdinaryFormula()
    {
        // SUM(TEXTBEFORE(B1:B3,",")): Excel writes B1:B3 as a value (an implicit intersection).
        var tokens = XlsbFormulaCompiler.Compile("SUM(_xlfn.TEXTBEFORE(B1:B3,\",\"))", new XlsbFormulaWorkbook(["Sheet1"]), XlsbFormulaKind.Cell, 0).Tokens;

        tokens[0].Should().Be(0x23); // the function's name
        tokens[5].Should().Be(0x45); // B1:B3, value
    }

    [Theory]
    [InlineData("USDOLLAR(1,2)", 0x42, 204)]
    [InlineData("DATESTRING(1)", 0x41, 352)]
    [InlineData("NUMBERSTRING(1,2)", 0x41, 353)]
    [InlineData("PHONETIC(B1)", 0x41, 360)]
    [InlineData("RTD(\"a\",\"\",\"b\",\"c\",\"d\")", 0x42, 379)]
    public void AFunctionExcelStoresByNumber_IsWrittenAndReadByNumber(string formula, byte token, int index)
    {
        var tokens = XlsbFormulaCompiler.Compile(formula, new XlsbFormulaWorkbook(["Sheet1"]), XlsbFormulaKind.Cell, 0).Tokens;
        var call = Array.LastIndexOf(tokens, token);
        var number = token == 0x41 ? tokens[call + 1] | (tokens[call + 2] << 8) : tokens[call + 2] | (tokens[call + 3] << 8);
        number.Should().Be(index);

        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetFormula(new CellAddress(sheet.Id, 1, 1), formula);
        using var stream = new MemoryStream();
        var saved = new XlsbFileAdapter().SaveWithWarnings(workbook, stream);
        var loaded = new XlsbFileAdapter().LoadWithWarnings(new MemoryStream(stream.ToArray()), false);

        saved.Warnings.Should().BeEmpty();
        loaded.Warnings.Should().BeEmpty();
        loaded.Workbook.Sheets[0].GetCell(new CellAddress(loaded.Workbook.Sheets[0].Id, 1, 1))!.FormulaText.Should().Be(formula);
    }
}
