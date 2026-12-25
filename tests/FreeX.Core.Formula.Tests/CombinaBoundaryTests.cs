using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class CombinaBoundaryTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=COMBINA(2147483646,2)")]
    [InlineData("=COMBINA(2147483645,3)")]
    [InlineData("=COMBINA(1,2147483647)")]
    [InlineData("=COMBINA(2,2147483646)")]
    public void CombinedPopulationAtInt32Limit_ReturnsNum(string formula)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData("=COMBINA(1,2147483646)", 1d)]
    [InlineData("=COMBINA(2,2147483645)", 2147483646d)]
    [InlineData("=COMBINA(2147483646,1)", 2147483646d)]
    [InlineData("=COMBINA(2147483646,0)", 1d)]
    public void CombinedPopulationBelowLimitAndTrivialCases_RemainValid(string formula, double expected)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=COMBINA(2147483645,2)", 2.30584300384498e18)]
    [InlineData("=COMBINA(2147483644,3)", 1.65058671212964e27)]
    public void CombinedPopulationJustBelowLimit_ComputesFiniteResult(string formula, double excelValue)
    {
        var result = _eval.Evaluate(formula, MakeSheet()).Should().BeOfType<NumberValue>().Subject;
        result.Value.Should().BeApproximately(excelValue, excelValue * 1e-14);
    }

    private static Sheet MakeSheet() => new Workbook().AddSheet("Sheet1");
}
