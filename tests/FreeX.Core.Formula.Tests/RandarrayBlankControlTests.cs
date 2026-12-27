using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Theory]
    [InlineData("=RANDARRAY(D1)")]
    [InlineData("=RANDARRAY(2,D1)")]
    [InlineData("=RANDARRAY(D1:D1)")]
    [InlineData("=RANDARRAY(2,D1:D1)")]
    public void Randarray_ExplicitBlankDimensionReturnsCalc(string formula)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(ErrorValue.Calc);
    }

    [Theory]
    [InlineData("=RANDARRAY(2,2,D1,D1)")]
    [InlineData("=RANDARRAY(2,2,D1:D1,D1:D1,TRUE)")]
    public void Randarray_ExplicitBlankBoundsAreZero(string formula)
    {
        var result = _eval.Evaluate(formula, MakeSheet()).Should().BeOfType<RangeValue>().Subject;
        result.RowCount.Should().Be(2);
        result.ColCount.Should().Be(2);
        result.Cells[1, 1].Should().Be(new NumberValue(0));
    }

    [Theory]
    [InlineData("=RANDARRAY(2,2,1,D1)")]
    [InlineData("=RANDARRAY(2,2,1,D1:D1)")]
    public void Randarray_ExplicitBlankMaximumCanBeBelowMinimum(string formula)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(ErrorValue.Value);
    }
}
