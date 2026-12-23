using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class DateOffsetCoercionTests
{
    [Theory]
    [InlineData(false, "=EDATE(\"1/31/2024\",1)", 45351)]
    [InlineData(false, "=EOMONTH(\"1/31/2024\",1)", 45351)]
    [InlineData(true, "=EDATE(\"1/31/2024\",1)", 42428)]
    [InlineData(true, "=EOMONTH(\"1/31/2024\",1)", 42428)]
    [InlineData(true, "=EDATE(\"1/1/1904\",0)", -1462)]
    [InlineData(true, "=EDATE(\"45292\",0)", 43830)]
    [InlineData(true, "=EDATE(\"0\",0)", -1462)]
    [InlineData(true, "=EDATE(0,-48)", -1461)]
    [InlineData(true, "=EOMONTH(0,-48)", -1431)]
    [InlineData(true, "=EDATE(1,-1)", -30)]
    [InlineData(true, "=EOMONTH(1,-1)", -1)]
    [InlineData(true, "=EDATE(31,-47)", -1401)]
    [InlineData(true, "=EOMONTH(31,-47)", -1371)]
    [InlineData(false, "=EDATE(45292,\"1.9\")", 45323)]
    [InlineData(false, "=EOMONTH(45292,\"-1.9\")", 45291)]
    public void MatchesExcelDateAndMonthCoercion(bool date1904, string formula, double expected)
    {
        var workbook = new Workbook { Uses1904DateSystem = date1904 };
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=EDATE(\"bad\",1)")]
    [InlineData("=EOMONTH(\"bad\",1)")]
    [InlineData("=EDATE(45292,TRUE)")]
    [InlineData("=EOMONTH(45292,FALSE)")]
    [InlineData("=EDATE(45292,\"bad\")")]
    [InlineData("=EOMONTH(45292,\"\")")]
    [InlineData("=EDATE(\"bad\",NA())")]
    public void InvalidArgumentsReturnValueError(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=EDATE(,1)")]
    [InlineData("=EOMONTH(1,)")]
    [InlineData("=EDATE(1,NA())")]
    public void OmittedOrErrorArgumentsReturnNA(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.NA);
    }

    [Theory]
    [InlineData("=EDATE(0,-49)")]
    [InlineData("=EOMONTH(-1,0)")]
    public void OutOfCalendarRangeReturnsNum(string formula)
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Num);
    }

    [Fact]
    public void TextCellsUseTheWorkbookCalendar()
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("1/31/2024"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("45292"));
        var evaluator = new FormulaEvaluator();
        evaluator.Evaluate("=EDATE(A1,1)", sheet, workbook).Should().Be(new NumberValue(43889));
        evaluator.Evaluate("=EOMONTH(A1,1)", sheet, workbook).Should().Be(new NumberValue(43889));
        evaluator.Evaluate("=EDATE(A2,0)", sheet, workbook).Should().Be(new NumberValue(45292));
        evaluator.Evaluate("=EDATE(A3,1)", sheet, workbook).Should().Be(new NumberValue(31));
    }
}
