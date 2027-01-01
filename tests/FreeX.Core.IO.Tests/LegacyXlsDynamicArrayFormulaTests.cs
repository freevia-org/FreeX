using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A dynamic formula (typed in FreeX, or read from an .xlsx) that Excel 365 evaluates as an array
/// is saved to .xls as an array formula, as Excel's own .xls save writes it. As a plain formula,
/// Excel took each range in it for the formula's own row only: after a full recalculation
/// =SUM(IF(A1:A3>1,A1:A3)) gave 0 instead of 5, =MAX(A1:A3*2) #VALUE! instead of 6. A formula that
/// gives the same either way (=A1+B1, =SUM(A1:A3)) stays plain, as Excel keeps it.
/// </summary>
public sealed class LegacyXlsDynamicArrayFormulaTests
{
    // Each as Excel 365 saved it to .xls when typed as a dynamic formula in E1: an array formula
    // (true) or a plain one (false).
    [Theory]
    [InlineData("SUM(IF(A1:A3>1,A1:A3))", true)]
    [InlineData("SUM(LEN(A1:A3))", true)]
    [InlineData("SUMPRODUCT(A1:A3*2)", true)]
    [InlineData("MAX(A1:A3*2)", true)]
    [InlineData("INDEX(A1:A3*2,2)", true)]
    [InlineData("AVERAGE(IF(A1:A3>1,A1:A3))", true)]
    [InlineData("TEXTJOIN(\",\",TRUE,A1:A3&\"x\")", true)]
    [InlineData("SUM(A1:A3*B1:B3)", true)]
    [InlineData("MIN(ABS(A1:A3-2))", true)]
    [InlineData("AND(A1:A3>0)", true)]
    [InlineData("SUM((A1:A3>1)*1)", true)]
    [InlineData("SUM(IF(A1:A3>1,1,0))", true)]
    [InlineData("SUM(ROW(A1:A3))", true)]
    [InlineData("SUM(COLUMN(A1:C1))", true)]
    [InlineData("A1+B1", false)]
    [InlineData("SUM(A1:A3)", false)]
    [InlineData("COUNTIF(A1:A3,\">1\")", false)]
    [InlineData("CONCAT(A1:A3)", false)]
    [InlineData("ROWS(A1:A3)", false)]
    [InlineData("VLOOKUP(2,A1:B3,2,FALSE)", false)]
    [InlineData("XLOOKUP(2,A1:A3,B1:B3)", false)]
    [InlineData("N(A1:A3)", false)]
    [InlineData("MATCH(2,A1:A3,0)", false)]
    // An intersection stays plain; a call to a function Excel does not have is an array, even of a
    // cell or a number (isxl_xl.xls, saved by Excel 365).
    [InlineData("SUM(B1:B2 B1:B3)", false)]
    [InlineData("IF(B1>0,B1:B3 B2,0)", false)]
    [InlineData("B1:B3 B2", false)]
    [InlineData("1+MYUDF(B1:B3,\"x(\")", true)]
    [InlineData("MYUDF(B1)", true)]
    [InlineData("MYUDF(1)", true)]
    public void OneCellDynamicFormula_IsAnArrayWhereExcelMakesOne(string formula, bool array)
    {
        var workbook = WithData();
        var sheet = workbook.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 1, 5), new Cell { FormulaText = formula, Value = new NumberValue(1) });

        var cell = (HSSFCell)Save(workbook).GetSheetAt(0).GetRow(0).GetCell(4);

        cell.IsPartOfArrayFormulaGroup.Should().Be(array);
        if (array)
            cell.ArrayFormulaRange.FormatAsString().Should().Be("E1");
    }

    [Fact]
    public void PlainFormulaReadFromAFile_StaysPlain()
    {
        // A plain formula from an .xls or .xlsx is evaluated with implicit intersection already.
        var workbook = WithData();
        var sheet = workbook.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 1, 5),
            new Cell { FormulaText = "SUM(IF(A1:A3>1,A1:A3))", Value = new NumberValue(0), ArrayMode = FormulaArrayMode.Implicit });

        var cell = (HSSFCell)Save(workbook).GetSheetAt(0).GetRow(0).GetCell(4);

        cell.IsPartOfArrayFormulaGroup.Should().BeFalse();
    }

    [Fact]
    public void SpillReadFromAnXlsx_IsAnArrayOverTheCellsItFilled()
    {
        // Read from an .xlsx and not recalculated since: the cells it filled come from the file.
        var workbook = WithData();
        var sheet = workbook.Sheets[0];
        var anchor = new CellAddress(sheet.Id, 1, 5);
        sheet.SetCell(anchor, new Cell { FormulaText = "LEN(A1:A3)", Value = new NumberValue(1) });
        sheet.SetProvisionalSpillCell(anchor, 2, 5, Cell.FromValue(new NumberValue(1)));
        sheet.SetProvisionalSpillCell(anchor, 3, 5, Cell.FromValue(new NumberValue(1)));

        var cell = (HSSFCell)Save(workbook).GetSheetAt(0).GetRow(0).GetCell(4);

        cell.IsPartOfArrayFormulaGroup.Should().BeTrue();
        cell.ArrayFormulaRange.FormatAsString().Should().Be("E1:E3");
    }

    // A range given straight to a value argument of the whole formula stays a value, each cell of
    // the array taking its own row, as Excel writes {=ISNUMBER(A1:A3)}: as an array it gave
    // #VALUE! in Excel. Inside another call it is an array, as Excel writes {=SUM(LEN(A1:A3))}.
    [Theory]
    [InlineData("ISNUMBER(A1:A3)", 3u, Ptg.CLASS_VALUE)]
    [InlineData("LEN(A1:A3)", 3u, Ptg.CLASS_VALUE)]
    [InlineData("SUM(LEN(A1:A3))", 1u, Ptg.CLASS_ARRAY)]
    [InlineData("IFERROR(A1:A3/0,0)", 3u, Ptg.CLASS_ARRAY)]
    public void RangeInAnArray_HasExcelsClass(string formula, uint rows, byte areaClass)
    {
        var workbook = WithData();
        var sheet = workbook.Sheets[0];
        var anchor = new CellAddress(sheet.Id, 1, 5);
        sheet.SetCell(anchor, new Cell { FormulaText = formula, Value = new NumberValue(1) });
        for (uint row = 2; row <= rows; row++)
            sheet.SetProvisionalSpillCell(anchor, row, 5, Cell.FromValue(new NumberValue(1)));

        var cell = (HSSFCell)Save(workbook).GetSheetAt(0).GetRow(0).GetCell(4);

        Ptg[] tokens = [];
        ExcelArrayFormulaClasses.Update(cell, array => { tokens = array; return false; });
        tokens.OfType<AreaPtg>().Should().ContainSingle().Which.PtgClass.Should().Be(areaClass);
    }

    private static Workbook WithData()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 1; row <= 3; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
        }

        return workbook;
    }

    private static HSSFWorkbook Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return new HSSFWorkbook(new MemoryStream(stream.ToArray()));
    }
}
