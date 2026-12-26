using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class FvscheduleCoercionTests
{
    [Theory]
    [InlineData("=FVSCHEDULE(100,\"0.1\")", 110)]
    [InlineData("=FVSCHEDULE(\"100\",0.1)", 110)]
    public void ScalarNumericText_IsCoerced(string formula, double expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook)
            .Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(expected, 1e-10);
    }

    [Fact]
    public void ScheduleRange_RejectsTextAndPropagatesFirstInvalidCell()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new TextValue("0.1")));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), Cell.FromValue(ErrorValue.NA));
        var evaluator = new FormulaEvaluator();
        evaluator.Evaluate("=FVSCHEDULE(100,A1)", sheet, workbook)
            .Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(110, 1e-10);
        evaluator.Evaluate("=FVSCHEDULE(100,A1:A1)", sheet, workbook)
            .Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(110, 1e-10);
        evaluator.Evaluate("=FVSCHEDULE(100,A1:A2)", sheet, workbook).Should().Be(ErrorValue.Value);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(ErrorValue.NA));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), Cell.FromValue(new TextValue("0.1")));
        evaluator.Evaluate("=FVSCHEDULE(100,A1:A2)", sheet, workbook).Should().Be(ErrorValue.NA);
    }

    [Fact]
    public void ScheduleRange_SkipsBlanksButRejectsBooleans()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new NumberValue(0.1)));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), Cell.FromValue(new NumberValue(0.2)));
        var evaluator = new FormulaEvaluator();
        evaluator.Evaluate("=FVSCHEDULE(100,A1:A3)", sheet, workbook)
            .Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(132, 1e-10);
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), Cell.FromValue(new BoolValue(true)));
        evaluator.Evaluate("=FVSCHEDULE(100,A1:A3)", sheet, workbook).Should().Be(ErrorValue.Value);
    }

    [Fact]
    public void SingletonArray_DoesNotCoerceNumericText()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate("=FVSCHEDULE(100,{\"0.1\"})", sheet, workbook)
            .Should().Be(ErrorValue.Value);
    }
}
