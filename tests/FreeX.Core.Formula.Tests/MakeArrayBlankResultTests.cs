using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Theory]
    [InlineData("=MAKEARRAY(2,2,LAMBDA(r,c,D1))")]
    [InlineData("=MAKEARRAY(2,2,LAMBDA(r,c,D1:D1))")]
    public void MakeArray_BlankLambdaResultPreservesBlankProvenance(string formula)
    {
        var result = _eval.Evaluate(formula, MakeSheet()).Should().BeOfType<RangeValue>().Subject;
        result.RowCount.Should().Be(2);
        result.ColCount.Should().Be(2);
        foreach (var cell in result.Flatten())
            cell.Should().Be(BlankValue.Instance);
    }

    [Theory]
    [InlineData("=ISBLANK(INDEX(MAKEARRAY(2,2,LAMBDA(r,c,D1)),2,2))")]
    [InlineData("=ISBLANK(INDEX(MAKEARRAY(2,2,LAMBDA(r,c,D1:D1)),2,2))")]
    public void MakeArray_BlankLambdaResultIsBlankThroughIndex(string formula)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(new BoolValue(true));
    }

    [Fact]
    public void MakeArray_EmptyTextAndErrorsRemainDistinctFromBlank()
    {
        var text = _eval.Evaluate("=MAKEARRAY(1,1,LAMBDA(r,c,\"\"))", MakeSheet())
            .Should().BeOfType<RangeValue>().Subject;
        var error = _eval.Evaluate("=MAKEARRAY(1,1,LAMBDA(r,c,NA()))", MakeSheet())
            .Should().BeOfType<RangeValue>().Subject;
        text.Cells[0, 0].Should().Be(new TextValue(""));
        error.Cells[0, 0].Should().Be(ErrorValue.NA);
    }
}
