using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class PdurationSmallRateTests
{
    [Fact]
    public void PositiveRateThatRoundsGrowthBaseToOne_ReturnsDivByZero()
    {
        var sheet = new Sheet(SheetId.New(), "S");
        new FormulaEvaluator().Evaluate("=PDURATION(1E-20,100,200)", sheet)
            .Should().Be(ErrorValue.DivByZero);
        new FormulaEvaluator().Evaluate("=PDURATION(0,100,200)", sheet)
            .Should().Be(ErrorValue.Num);
    }
}
