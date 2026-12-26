using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class ByAxisLambdaResultTests
{
    [Theory]
    [InlineData("=BYROW({1,2;3,4},LAMBDA(r,LAMBDA(x,x)))", 2, 1)]
    [InlineData("=BYCOL({1,2;3,4},LAMBDA(c,LAMBDA(x,x)))", 1, 2)]
    public void LambdaResults_ProduceCellErrors(string formula, int rows, int cols)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        var result = new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().BeOfType<RangeValue>().Subject;
        result.RowCount.Should().Be(rows);
        result.ColCount.Should().Be(cols);
        foreach (var cell in result.Cells)
            cell.Should().Be(ErrorValue.Calc);
    }

    [Theory]
    [InlineData("=BYROW({1,2;3,4},LAMBDA(r,IF(INDEX(r,1,1)=1,NA(),SUM(r))))", 2, 1)]
    [InlineData("=BYCOL({1,2;3,4},LAMBDA(c,IF(INDEX(c,1,1)=1,1/0,SUM(c))))", 1, 2)]
    public void ScalarErrors_RemainInTheirOwnResultCells(string formula, int rows, int cols)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        var result = new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().BeOfType<RangeValue>().Subject;
        result.RowCount.Should().Be(rows);
        result.ColCount.Should().Be(cols);
        result.Cells[0, 0].Should().Be(formula.StartsWith("=BYROW") ? ErrorValue.NA : ErrorValue.DivByZero);
        result.Cells[rows - 1, cols - 1].Should().Be(new NumberValue(formula.StartsWith("=BYROW") ? 7 : 6));
    }
}
