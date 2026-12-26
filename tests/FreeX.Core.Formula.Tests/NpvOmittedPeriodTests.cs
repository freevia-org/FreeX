using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class NpvOmittedPeriodTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=NPV(0.1,,100)", 100 / 1.21)]
    [InlineData("=NPV(0.1,100,,100)", 100 / 1.1 + 100 / 1.331)]
    [InlineData("=NPV(0.1,,,100)", 100 / 1.331)]
    [InlineData("=NPV(0.1,B1,100)", 100 / 1.1)]
    [InlineData("=NPV(0.1,100,)", 100 / 1.1)]
    public void OmittedCashFlowOccupiesPeriodButBlankReferenceIsIgnored(string formula, double expected)
    {
        var result = _eval.Evaluate(formula, MakeSheet()).Should().BeOfType<NumberValue>().Subject;
        result.Value.Should().BeApproximately(expected, 1e-10);
    }

    [Fact]
    public void EmptyTextLiteral_RemainsValueError()
    {
        _eval.Evaluate("=NPV(0.1,\"\",100)", MakeSheet()).Should().Be(ErrorValue.Value);
    }

    private static Sheet MakeSheet() => new Sheet(SheetId.New(), "S");
}
