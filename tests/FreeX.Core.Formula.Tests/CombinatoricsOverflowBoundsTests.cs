using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class CombinatoricsOverflowBoundsTests
{
    private readonly FormulaEvaluator _eval = new();
    private readonly Sheet _sheet = new(SheetId.New(), "S");

    [Theory]
    [InlineData("=FACT(171)")]
    [InlineData("=FACT(2147483648)")]
    [InlineData("=FACT(1E100)")]
    [InlineData("=PERMUT(171,171)")]
    [InlineData("=PERMUT(1000000000,1000000000)")]
    [InlineData("=PERMUT(2147483646,2147483645)")]
    public void OverflowReturnsNum(string formula)
    {
        _eval.Evaluate(formula, _sheet).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData("=FACT(170.9)")]
    [InlineData("=PERMUT(170,170)")]
    public void LargestFiniteFactorialRemainsFinite(string formula)
    {
        var result = _eval.Evaluate(formula, _sheet).Should().BeOfType<NumberValue>().Subject;
        result.Value.Should().BeApproximately(7.257415615307999e306, 1e294);
    }

    [Theory]
    [InlineData("=FACT(0)", 1)]
    [InlineData("=PERMUT(5,0)", 1)]
    [InlineData("=PERMUT(5,1)", 5)]
    [InlineData("=PERMUT(5,3)", 60)]
    public void OrdinaryInputsRemainUnchanged(string formula, double expected)
    {
        _eval.Evaluate(formula, _sheet).Should().Be(new NumberValue(expected));
    }
}
