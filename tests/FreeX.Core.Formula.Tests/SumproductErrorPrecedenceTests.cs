using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class SumproductErrorPrecedenceTests
{
    [Theory]
    [InlineData("=SUMPRODUCT({1,2},{1;#N/A})", "#N/A")]
    [InlineData("=SUMPRODUCT({1;#N/A},{1,2})", "#N/A")]
    [InlineData("=SUMPRODUCT({1,2},{1;#DIV/0!})", "#DIV/0!")]
    [InlineData("=SUMPRODUCT({1,2},{1;2},#N/A)", "#N/A")]
    [InlineData("=SUMPRODUCT({1,2},{1;2})", "#VALUE!")]
    public void MismatchedArrays_PropagateErrorsBeforeDimensionFailure(string formula, string expected)
    {
        var sheet = new Sheet(SheetId.New(), "S");
        var result = new FormulaEvaluator().Evaluate(formula, sheet);
        result.Should().BeOfType<ErrorValue>().Which.Code.Should().Be(expected);
    }
}
