using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class WorkdayCoercionTests
{
    [Theory]
    [InlineData(false, "=WORKDAY(\"1/1/2024\",1)", 45293)]
    [InlineData(false, "=NETWORKDAYS(\"1/1/2024\",\"1/5/2024\")", 5)]
    [InlineData(true, "=WORKDAY(\"1/1/2024\",1)", 42369)]
    [InlineData(true, "=NETWORKDAYS(\"1/1/2024\",\"1/5/2024\")", 4)]
    [InlineData(true, "=WORKDAY(\"45292\",1)", 43831)]
    [InlineData(true, "=WORKDAY(\"1/1/1904\",0)", -1462)]
    [InlineData(false, "=WORKDAY(60,1)", 61)]
    [InlineData(false, "=NETWORKDAYS(60,61)", 2)]
    [InlineData(false, "=NETWORKDAYS(61,60)", -2)]
    [InlineData(false, "=NETWORKDAYS(0,0)", 0)]
    [InlineData(true, "=NETWORKDAYS(0,0)", 1)]
    [InlineData(true, "=WORKDAY(1,-1)", 0)]
    [InlineData(false, "=WORKDAY(45292,\"1.9\")", 45293)]
    [InlineData(false, "=WORKDAY(0,0,NA())", 0)]
    [InlineData(true, "=NETWORKDAYS(0,0,)", 1)]
    [InlineData(true, "=WORKDAY(43830,1,\"1/2/2024\")", 43832)]
    [InlineData(true, "=NETWORKDAYS(43830,43834,\"1/2/2024\")", 5)]
    [InlineData(true, "=NETWORKDAYS(43830,43834,43831)", 4)]
    public void MatchesExcelCalendarAndScalarArguments(bool date1904, string formula, double expected)
    {
        var workbook = new Workbook { Uses1904DateSystem = date1904 };
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=WORKDAY(\"bad\",1)")]
    [InlineData("=NETWORKDAYS(\"bad\",1)")]
    [InlineData("=WORKDAY(TRUE,1)")]
    [InlineData("=NETWORKDAYS(TRUE,2)")]
    [InlineData("=WORKDAY(45292,TRUE)")]
    [InlineData("=WORKDAY(45292,\"bad\")")]
    [InlineData("=WORKDAY(45292,1,TRUE)")]
    [InlineData("=NETWORKDAYS(45292,45296,TRUE)")]
    [InlineData("=WORKDAY(\"bad\",NA())")]
    [InlineData("=NETWORKDAYS(\"bad\",NA())")]
    public void InvalidScalarArgumentsReturnValue(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=WORKDAY(45292,)")]
    [InlineData("=WORKDAY(,1)")]
    [InlineData("=NETWORKDAYS(,1)")]
    [InlineData("=NETWORKDAYS(1,)")]
    [InlineData("=WORKDAY(NA(),\"bad\")")]
    public void RequiredOmissionsAndErrorsPropagateNA(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.NA);
    }

    [Theory]
    [InlineData("=WORKDAY(0,-1)")]
    [InlineData("=WORKDAY(\"1/1/1904\",1)")]
    [InlineData("=NETWORKDAYS(-1,1)")]
    public void RejectsOutOfRangeDates(string formula)
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Num);
    }

    [Fact]
    public void ReferencedTextUsesWorkbookCalendar()
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("1/1/2024"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("1/2/2024"));
        var evaluator = new FormulaEvaluator();
        evaluator.Evaluate("=WORKDAY(A1,1)", sheet, workbook).Should().Be(new NumberValue(43831));
        evaluator.Evaluate("=NETWORKDAYS(A1,\"1/5/2024\")", sheet, workbook).Should().Be(new NumberValue(-1041));
        evaluator.Evaluate("=NETWORKDAYS(43830,43834,A2)", sheet, workbook).Should().Be(new NumberValue(4));
        evaluator.Evaluate("=NETWORKDAYS(A3,A3)", sheet, workbook).Should().Be(new NumberValue(1));
    }
}
