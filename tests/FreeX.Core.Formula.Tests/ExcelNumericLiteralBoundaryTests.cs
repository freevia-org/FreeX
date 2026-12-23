using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public sealed class ExcelNumericLiteralBoundaryTests
{
    private readonly FormulaEvaluator _evaluator = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Data");

    [Theory]
    [InlineData("=0.1234567890123459", 0.123456789012345)]
    [InlineData("=0.9999999999999999", 0.999999999999999)]
    [InlineData("=9999999999999999", 9999999999999990d)]
    [InlineData("=1.234567890123459E-20", 1.23456789012345e-20)]
    [InlineData("=-0.1234567890123459", -0.123456789012345)]
    [InlineData("=SUM({-0.1234567890123459})", -0.123456789012345)]
    public void LiteralDigitsAreTruncatedBeforeBinaryConversion(string formula, double expected) =>
        Assert.Equal(new NumberValue(expected), _evaluator.Evaluate(formula, _sheet));

    [Theory]
    [InlineData("=QUARTILE.INC({10,20},-0.9)")]
    [InlineData("=1+QUARTILE.INC({10,20},-0.01)")]
    [InlineData("=PERCENTILE.EXC({10,20,30,40,50},0.16666666666666666)")]
    public void ValuesBelowTheValidBoundaryReturnNum(string formula) =>
        Assert.Equal(ErrorValue.Num, _evaluator.Evaluate(formula, _sheet));

    [Fact]
    public void TruncatedLiteralCanRemainInsideExclusivePercentileBoundary()
    {
        var result = Assert.IsType<NumberValue>(_evaluator.Evaluate(
            "=PERCENTILE.EXC({10,20},0.6666666666666667)", _sheet));
        Assert.InRange(result.Value, 19.9999999999999, 20);
    }
}
