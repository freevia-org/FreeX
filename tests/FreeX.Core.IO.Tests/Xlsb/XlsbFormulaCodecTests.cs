using FluentAssertions;
using FreeX.Core.IO.Xlsb;

namespace FreeX.Core.IO.Tests.Xlsb;

/// <summary>Formula text to BIFF12 tokens (as Excel writes them in .xlsb) and back.</summary>
public sealed class XlsbFormulaCodecTests
{
    private static XlsbFormulaWorkbook NewWorkbook()
    {
        var workbook = new XlsbFormulaWorkbook(["Data", "Other Sheet", "Sheet3"]);
        workbook.AddName(new XlsbDefinedName { Name = "Rate", Formula = "Data!$B$1" });
        workbook.AddName(new XlsbDefinedName { Name = "Local", ScopeSheet = 1, Formula = "1" });
        return workbook;
    }

    [Theory]
    [InlineData("SUM(A2:A3)*2+IF(A3,1,2)")]
    [InlineData("'Other Sheet'!A1&\"x\"")]
    [InlineData("Data:Sheet3!$A$1")]
    [InlineData("{1,2;\"a\",TRUE}")]
    [InlineData("-A1^2")]
    [InlineData("(A1+B1)*C1")]
    [InlineData("A1%")]
    [InlineData("#N/A")]
    [InlineData("SUM((A1,B2))")]
    [InlineData("SUM(A1:B2 B1:C3)")]
    [InlineData("Rate*2")]
    [InlineData("'Other Sheet'!Local")]
    [InlineData("IFERROR(1/0,\"e\")")]
    [InlineData("$A$1:B$2")]
    [InlineData("SUM(A:A)")]
    [InlineData("SUM(1:3)")]
    [InlineData("SUM(INDEX(A1:B3,1,1):B5)")]
    [InlineData("1E+300")]
    [InlineData("\"a\"\"b\"")]
    [InlineData("_xlfn.XLOOKUP(A1,B:B,C:C)")]
    [InlineData("_xlfn.CONCAT(A1,B1)")]
    [InlineData("CHOOSE(2,\"a\",\"b\",\"c\")")]
    [InlineData("IF(A1>0,\"pos\")")]
    [InlineData("NOW()-TODAY()")]
    [InlineData("Data!#REF!+1")]
    [InlineData("VLOOKUP(A1,Data!$A$1:$C$10,3,FALSE)")]
    [InlineData("SUMPRODUCT((A1:A3>1)*(B1:B3))")]
    [InlineData("COUNTIFS(A:A,\">1\",B:B,\"<>x\")")]
    [InlineData("ROUND(PI(),2)")]
    [InlineData("OFFSET(A1,1,1,2,2)")]
    [InlineData("MyUndefinedName+1")]
    [InlineData("0.1+-0.25")]
    [InlineData("A1<>B1")]
    [InlineData("TEXT(A1,\"0.00\")")]
    [InlineData("SUM(,1)")]
    public void CellFormula_RoundTrips(string formula)
    {
        var workbook = NewWorkbook();
        var compiled = XlsbFormulaCompiler.Compile(formula, workbook, XlsbFormulaKind.Cell, sheetIndex: 0, baseRow: 4, baseColumn: 2);

        var text = XlsbFormulaDecompiler.Decompile(compiled.Tokens, compiled.ExtraData, workbook, XlsbFormulaKind.Cell, 4, 2);

        text.Should().Be(formula);
    }

    [Fact]
    public void SimpleSum_MatchesExcelTokenBytes()
    {
        // Excel 2016 writes =A1+B1 (value class) as PtgRefV A1, PtgRefV B1, PtgAdd.
        var compiled = XlsbFormulaCompiler.Compile("A1+B1", NewWorkbook(), XlsbFormulaKind.Cell, 0);

        compiled.Tokens.Should().Equal(
            0x44, 0, 0, 0, 0, 0x00, 0xC0,
            0x44, 0, 0, 0, 0, 0x01, 0xC0,
            0x03);
        compiled.ExtraData.Should().BeEmpty();
    }

    [Fact]
    public void SumOverRange_UsesReferenceClassForTheRange()
    {
        var compiled = XlsbFormulaCompiler.Compile("SUM($A$1:$A$3)", NewWorkbook(), XlsbFormulaKind.Cell, 0);

        compiled.Tokens[0].Should().Be(0x25, "SUM takes references, so the area keeps reference class");
        compiled.Tokens[^4].Should().Be(0x42, "the function result is a value");
    }

    [Fact]
    public void FutureFunction_IsCalledThroughHiddenName()
    {
        var workbook = NewWorkbook();
        var compiled = XlsbFormulaCompiler.Compile("_xlfn.XLOOKUP(1,A1:A2,B1:B2)", workbook, XlsbFormulaKind.Cell, 0);

        var name = workbook.Names[^1];
        name.Name.Should().Be("_xlfn.XLOOKUP");
        name.IsFunction.Should().BeTrue();
        name.IsFutureFunction.Should().BeTrue();
        compiled.Tokens[^4].Should().Be(0x42);
        compiled.Tokens[^3].Should().Be(4, "three arguments plus the function name");
        compiled.Tokens[^2].Should().Be(0xFF);
    }

    [Fact]
    public void VolatileFunction_StartsWithAttrVolatile()
    {
        var compiled = XlsbFormulaCompiler.Compile("NOW()", NewWorkbook(), XlsbFormulaKind.Cell, 0);

        compiled.Tokens.Take(4).Should().Equal(0x19, 0x01, 0x00, 0x00);
    }

    [Fact]
    public void ValidationFormula_StoresRelativeReferencesAsOffsets()
    {
        var workbook = NewWorkbook();
        var compiled = XlsbFormulaCompiler.Compile("A5>B$1", workbook, XlsbFormulaKind.DataValidation, 0, baseRow: 4, baseColumn: 0);

        compiled.Tokens[0].Should().Be(0x4C, "a relative reference in a validation formula is PtgRefN");
        XlsbFormulaDecompiler.Decompile(compiled.Tokens, compiled.ExtraData, workbook, XlsbFormulaKind.DataValidation, 4, 0)
            .Should().Be("A5>B$1");
        XlsbFormulaDecompiler.Decompile(compiled.Tokens, compiled.ExtraData, workbook, XlsbFormulaKind.DataValidation, 5, 1)
            .Should().Be("B6>C$1", "relative parts follow the cell the rule is evaluated for");
    }

    [Theory]
    [InlineData("_xlfn.LAMBDA(_xlpm.x,_xlpm.x+1)(2)")]
    [InlineData("[1]Sheet1!A1")]
    [InlineData("Missing!A1")]
    public void UnsupportedFormula_Throws(string formula)
    {
        var act = () => XlsbFormulaCompiler.Compile(formula, NewWorkbook(), XlsbFormulaKind.Cell, 0);

        act.Should().Throw<XlsbFormulaException>();
    }

    [Fact]
    public void StructuredReference_ResolvesToTableCells()
    {
        var workbook = NewWorkbook();
        workbook.Tables.Add(new XlsbTableInfo("Sales", 0, new XlsbCellRange(0, 4, 0, 1), 1, 0, ["Region", "Amount"]));

        var compiled = XlsbFormulaCompiler.Compile("SUM(Sales[Amount])", workbook, XlsbFormulaKind.Cell, 0);

        XlsbFormulaDecompiler.Decompile(compiled.Tokens, compiled.ExtraData, workbook, XlsbFormulaKind.Cell)
            .Should().Be("SUM(Data!$B$2:$B$5)");
    }
}
