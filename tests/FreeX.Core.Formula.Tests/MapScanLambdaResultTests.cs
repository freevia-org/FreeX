using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class MapScanLambdaResultTests
{
    [Theory]
    [InlineData("=MAP({1,2},LAMBDA(x,LAMBDA(y,y)))")]
    [InlineData("=SCAN(0,{1,2},LAMBDA(a,v,LAMBDA(y,y)))")]
    public void LambdaResults_ProduceCellErrors(string formula)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        var result = new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().BeOfType<RangeValue>().Subject;
        result.RowCount.Should().Be(1);
        result.ColCount.Should().Be(2);
        foreach (var cell in result.Cells)
            cell.Should().Be(ErrorValue.Calc);
    }

    [Theory]
    [InlineData("=MAP({1,2},LAMBDA(x,{1,2}))")]
    [InlineData("=SCAN(0,{1,2},LAMBDA(a,v,{1,2}))")]
    public void MultiCellLambdaResults_ProduceWholeResultError(string formula)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Calc);
    }
}
