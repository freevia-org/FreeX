using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class SortOrderFloorTests
{
    [Theory]
    [InlineData("-1.1")]
    [InlineData("-1.5")]
    [InlineData("-1.9")]
    public void NegativeFractionBelowMinusOne_IsInvalid(string order)
    {
        var sheet = new Sheet(SheetId.New(), "S");
        new FormulaEvaluator().Evaluate($"=SORT({{2;1}},1,{order})", sheet)
            .Should().Be(ErrorValue.Value);
    }

    [Fact]
    public void NegativeFractionAboveMinusOne_SortsDescending()
    {
        var sheet = new Sheet(SheetId.New(), "S");
        var result = new FormulaEvaluator().Evaluate("=SORT({2;1},1,-0.9)", sheet);
        result.Should().BeOfType<RangeValue>().Which.Cells[0, 0].Should().Be(new NumberValue(2));
    }
}
