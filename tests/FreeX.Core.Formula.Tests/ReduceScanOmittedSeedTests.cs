using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Theory]
    [InlineData("=REDUCE(,{1,2},LAMBDA(a,b,a&\":\"&b))", "1:2")]
    [InlineData("=REDUCE(D1,{1,2},LAMBDA(a,b,a&\":\"&b))", ":1:2")]
    [InlineData("=REDUCE({1,2},LAMBDA(a,b,a&\":\"&b))", "1:2")]
    public void Reduce_OmittedSeedUsesFirstElementButBlankReferenceIsSupplied(string formula, string expected)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(new TextValue(expected));
    }

    [Theory]
    [InlineData("=SCAN(,{1,2},LAMBDA(a,b,a&\":\"&b))", true, "1:2")]
    [InlineData("=SCAN(D1,{1,2},LAMBDA(a,b,a&\":\"&b))", false, ":1:2")]
    [InlineData("=SCAN({1,2},LAMBDA(a,b,a&\":\"&b))", true, "1:2")]
    public void Scan_OmittedSeedUsesFirstElementButBlankReferenceIsSupplied(
        string formula, bool startsWithNumber, string second)
    {
        var result = _eval.Evaluate(formula, MakeSheet()).Should().BeOfType<RangeValue>().Subject;
        ScalarValue first = startsWithNumber ? new NumberValue(1) : new TextValue(":1");
        result.Cells[0, 0].Should().Be(first);
        result.Cells[0, 1].Should().Be(new TextValue(second));
    }
}
