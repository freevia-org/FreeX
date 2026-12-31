using System.Reflection;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;
using NPOI.SS.Util;
using CellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Array formulas (Ctrl+Shift+Enter) keep their array in every format, and in an .xls carry the
/// token classes Excel writes. The expected classes were read from .xls files Excel 365 saved:
/// R reference, V value, A array, for each reference and call in formula order.
/// </summary>
public sealed class LegacyXlsArrayFormulaClassTests
{
    [Theory]
    [InlineData("SUM(IF(B1:B3>1,B1:B3))", "Area:A Area:R IF:R")] // Excel 5; the IF classes NPOI wrote gave 0
    [InlineData("SUM(IFERROR(B1:B4,0))", "Name:R Area:A Call:A")] // Excel 6; reference classes gave #DIV/0!
    [InlineData("MAX(LEN(B1:B3&\"xx\"))", "Area:A LEN:A MAX:V")]
    [InlineData("AVERAGE(IF(ISNUMBER(B1:B4),B1:B4))", "Area:A ISNUMBER:A Area:R IF:R AVERAGE:V")]
    [InlineData("SUM(_xlfn._xlws.FILTER(B1:B3,B1:B3>1))", "Name:R Area:R Area:A Call:A")]
    [InlineData("SUM(_xlfn.XLOOKUP(2,B1:B3,B1:B3))", "Name:R Area:R Area:R Call:R")]
    [InlineData("SUM(VLOOKUP(B1:B3*1,B1:B3,1,0))", "Area:V Area:R VLOOKUP:A")]
    [InlineData("INDEX(B1:B3,MATCH(MAX(B1:B3),B1:B3,0))", "Area:R Area:R MAX:V Area:R MATCH:V INDEX:V")]
    [InlineData("SUM(N(OFFSET(B1,ROW(B1:B3)-1,0)))", "Ref:R Area:R ROW:A OFFSET:R N:A")]
    [InlineData("_xlfn.TEXTJOIN(\",\",TRUE,IF(B1:B3>1,B1:B3,\"\"))", "Name:R Area:A Area:R IF:R Call:V")]
    [InlineData("SUMPRODUCT(B1:B3*2)", "Area:A SUMPRODUCT:V")]
    [InlineData("B1:B3", "Area:V")]
    // A call under an operator at the top is worked out as the formula itself is; under an
    // operator in an argument, a function that returns a reference gives an array.
    [InlineData("SUM(IF(B1:B3>1,B1:B3))*2", "Area:A Area:R IF:R")]
    [InlineData("1+SUM(IFERROR(B1:B4,0))", "Name:R Area:A Call:A")]
    [InlineData("-SUM(IF(B1:B3>1,B1:B3))", "Area:A Area:R IF:R")]
    [InlineData("SUM(IF(B1:B3>1,B1:B3))&\"x\"", "Area:A Area:R IF:R")]
    [InlineData("1+MAX(LEN(B1:B3))", "Area:A LEN:A MAX:V")]
    [InlineData("1+INDEX(B1:B3,MATCH(MAX(B1:B3),B1:B3,0))", "Area:R Area:R MAX:V Area:R MATCH:V INDEX:V")]
    [InlineData("SUM(1+IF(B1:B3>1,B1:B3))", "Area:A Area:R IF:A")]
    [InlineData("SUM(IF(B1:B3>1,B1:B3)*2)", "Area:A Area:R IF:A")]
    [InlineData("1+SUM(MYUDF(B1:B3))", "Name:R Area:R Call:R")] // a user-defined function
    public void AOneCellArrayFormula_HasExcelsTokenClasses(string formula, string expected)
    {
        Classes(SaveArray(formula, rows: 1, cols: 1)).Should().Be(expected);
    }

    [Theory]
    [InlineData("B1:B3*2", "Area:V")]
    [InlineData("IF(B1:B3>1,B1:B3,0)", "Area:A Area:R IF:V")]
    [InlineData("_xlfn._xlws.SORT(B1:B3)", "Name:R Area:A Call:V")]
    [InlineData("ROW(B1:B3)", "Area:R ROW:V")]
    [InlineData("1+IF(B1:B3>1,B1:B3,0)", "Area:A Area:R IF:V")]
    [InlineData("-ROW(B1:B3)", "Area:R ROW:V")]
    public void AnArrayOverSeveralCells_HasExcelsTokenClasses(string formula, string expected)
    {
        Classes(SaveArray(formula, rows: 3, cols: 1)).Should().Be(expected);
    }

    // A one-cell array from an .xls was written to .xlsx (and .xlsb, which is written from the same
    // sheet) as an ordinary formula, so Excel worked out {=SUM(IFERROR(B1:B4,0))} as 1, not 6.
    [Fact]
    public void AOneCellArrayFromAnXls_StaysAnArrayInXlsx()
    {
        using var hssf = new HSSFWorkbook();
        var sheet = hssf.CreateSheet("Sheet1");
        for (var row = 0; row < 3; row++)
            sheet.CreateRow(row).CreateCell(1).SetCellValue(row + 1);
        sheet.GetRow(0).CreateCell(0);
        sheet.SetArrayFormula("SUM(B1:B3*2)", new CellRangeAddress(0, 0, 0, 0));
        using var xls = new MemoryStream();
        hssf.Write(xls);

        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(xls.ToArray()));
        var xlsxAdapter = new XlsxFileAdapter();
        using var xlsx = new MemoryStream();
        xlsxAdapter.Save(workbook, xlsx);

        var reloaded = xlsxAdapter.Load(new MemoryStream(xlsx.ToArray())).Sheets[0].GetCell(1, 1)!;
        reloaded.ArrayMode.Should().Be(FormulaArrayMode.Dynamic);
        reloaded.LegacyArrayRows.Should().Be(1u);
        reloaded.LegacyArrayCols.Should().Be(1u);
    }

    private static byte[] SaveArray(string formula, uint rows, uint cols)
    {
        var workbook = new Workbook("Arrays");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 1; row <= 3; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), Cell.FromValue(new NumberValue(row)));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 2), Cell.FromFormula("=1/0"));
        var anchor = Cell.FromFormula("=" + formula);
        anchor.ArrayMode = FormulaArrayMode.Dynamic;
        anchor.LegacyArrayRows = rows;
        anchor.LegacyArrayCols = cols;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 4), anchor);

        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    // The classes of the references and calls of the array anchored at D1, in formula order.
    private static string Classes(byte[] xls)
    {
        var sheet = (HSSFSheet)new HSSFWorkbook(new MemoryStream(xls)).GetSheetAt(0);
        var cell = (HSSFCell)sheet.GetRow(0).GetCell(3);
        cell.IsPartOfArrayFormulaGroup.Should().BeTrue();
        var formula = (FormulaRecordAggregate)cell.CellValueRecord;
        var sharedValues = typeof(FormulaRecordAggregate)
            .GetField("_sharedValueManager", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(formula)!;
        var array = (ArrayRecord)sharedValues.GetType().GetMethod("GetArrayRecord")!
            .Invoke(sharedValues, [formula.FormulaRecord.Row, formula.FormulaRecord.Column])!;
        return string.Join(" ", array.FormulaTokens
            .Where(token => token is OperandPtg or AbstractFunctionPtg && !token.IsBaseToken)
            .Select(token => Name(token) + ":" + (token.PtgClass switch
            {
                Ptg.CLASS_REF => "R",
                Ptg.CLASS_VALUE => "V",
                _ => "A",
            })));
    }

    private static string Name(Ptg token) => token switch
    {
        FuncVarPtg { FunctionIndex: 255 } => "Call",
        AbstractFunctionPtg function => function.Name,
        _ => token.GetType().Name.Replace("Ptg", "", StringComparison.Ordinal),
    };
}
