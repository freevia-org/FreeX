using System.IO;
using System.Reflection;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A plain formula such as =SUM(PV(B1:B3,...)) takes one cell of B1:B3 (implicit intersection,
/// Excel's @B1:B3), and Excel stores those references as value class. FreeX's .xls save gave them
/// reference class, so Excel evaluated the whole range: -8.37 where its own file shows #VALUE!.
/// Which arguments are values is checked against Excel's own .xls files in the release check.
/// </summary>
public sealed class LegacyXlsImplicitIntersectionTests
{
    private static Ptg[] Tokens(HSSFWorkbook book, int row, int col)
    {
        var cell = (HSSFCell)book.GetSheetAt(0).GetRow(row).GetCell(col);
        return ((NPOI.HSSF.Record.Aggregates.FormulaRecordAggregate)cell.CellValueRecord).FormulaTokens;
    }

    private static string Classes(Ptg[] tokens) =>
        string.Join(" ", tokens.Where(token => token is RefPtgBase or AreaPtgBase).Select(token => token.RVAType));

    [Fact]
    public void APlainFormulaRead_KeepsValueClassForRangesWhereAFunctionTakesAValue()
    {
        var workbook = new Workbook("Implicit");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 1; row <= 3; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
        void Plain(uint row, string formula)
        {
            var cell = Cell.FromFormula(formula);
            cell.ArrayMode = FormulaArrayMode.Implicit; // as the loaders read a plain formula
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), cell);
        }
        Plain(1, "SUM(PV(B1:B3,B1:B3,B1:B3))");
        Plain(2, "SUM(ISTEXT(B1:B3))");
        Plain(3, "SUMPRODUCT(ABS(B1:B3))");
        Plain(4, "SUM(B1:B3)+ABS(B2)");
        Plain(6, "SUM(DECIMAL(B1:B3,B1:B3))");
        Plain(7, "SUM(TRANSPOSE(B1:B3))");
        Plain(8, "SUM(LINEST(B1:B3,B1:B3,B1:B3,B1:B3))");
        Plain(9, "SUM(IFERROR(B1:B3,B1:B3))");
        Plain(10, "SUM(FILTER(B1:B3,B1:B3,B1:B3))");
        var dynamic = Cell.FromFormula("SUM(PV(B1:B3,B1:B3,B1:B3))"); // typed in FreeX
        sheet.SetCell(new CellAddress(sheet.Id, 5, 1), dynamic);

        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        var bytes = stream.ToArray();
        var book = new HSSFWorkbook(new MemoryStream(bytes));

        Classes(Tokens(book, 0, 0)).Should().Be("V V V", "PV takes values: Excel shows SUM(PV(@B1:B3,...))");
        Classes(Tokens(book, 1, 0)).Should().Be("V");
        Classes(Tokens(book, 2, 0)).Should().Be("A", "inside SUMPRODUCT, which takes arrays, the range is used whole");
        Classes(Tokens(book, 3, 0)).Should().Be("R V", "SUM takes a reference; ABS(B2) a value");
        Classes(Tokens(book, 5, 0)).Should().Be("V V", "Excel 365 shows SUM(DECIMAL(@B1:B3,@B1:B3)) for a function called by name too");
        Classes(Tokens(book, 6, 0)).Should().Be("V", "as Excel stores TRANSPOSE in a plain formula");
        Tokens(book, 7, 0).Should().NotContain(token => token is AreaPtgBase && token.PtgClass == Ptg.CLASS_VALUE,
            "Excel stores no LINEST argument as a value");
        Classes(Tokens(book, 8, 0)).Should().Be("V R", "Excel 365 shows SUM(@IFERROR(@B1:B3,B1:B3))");
        Tokens(book, 8, 0).OfType<FuncVarPtg>().Single(call => call.FunctionIndex == 255).PtgClass.Should().Be(Ptg.CLASS_VALUE);
        Classes(Tokens(book, 9, 0)).Should().Be("R R V", "FILTER is _xlfn._xlws.FILTER; Excel shows its third argument as @B1:B3");
        Tokens(book, 4, 0).Should().NotContain(token => token is AreaPtgBase && token.PtgClass == Ptg.CLASS_VALUE,
            "a formula written in FreeX is a dynamic one, which Excel evaluates over the whole range");

        var reloaded = new LegacyXlsFileAdapter().Load(new MemoryStream(bytes)).GetSheetAt(0);
        reloaded.GetCell(1, 1)!.FormulaText.Should().Be("SUM(PV(B1:B3,B1:B3,B1:B3))");
    }
}
