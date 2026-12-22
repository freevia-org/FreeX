using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Theory]
    [InlineData("=TAKE({1,2;3,4},A1,1)")]
    [InlineData("=TAKE({1,2;3,4},1,A1)")]
    [InlineData("=TAKE({1,2;3,4},,0)")]
    public void Take_ExplicitBlankCountIsZero(string formula)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(ErrorValue.Calc);
    }

    [Theory]
    [InlineData("=TEXTJOIN(\",\",FALSE,TAKE({1,2;3,4},,1))", "1,3")]
    [InlineData("=TEXTJOIN(\",\",FALSE,TAKE({1,2;3,4},1,))", "1,2")]
    [InlineData("=TEXTJOIN(\",\",FALSE,DROP({1,2;3,4},A1,1))", "2,4")]
    public void Slice_OmittedAndBlankCountsFollowExcel(string formula, string expected)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(new TextValue(expected));
    }
}
