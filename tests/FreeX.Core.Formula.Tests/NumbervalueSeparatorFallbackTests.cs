using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public sealed class NumbervalueSeparatorFallbackTests
{
    [Theory]
    [InlineData("=NUMBERVALUE(\"3.5\",\"X\",\"Y\")", 3.5)]
    [InlineData("=NUMBERVALUE(\"3.5\",\",\",\" \")", 3.5)]
    [InlineData("=NUMBERVALUE(\"1,234.5\",\"X\",\"Y\")", 1234.5)]
    [InlineData("=NUMBERVALUE(\"1,234.5\",\".\",\"/\")", 1234.5)]
    [InlineData("=NUMBERVALUE(\"3.5\",\",\",\".\")", 35)]
    [InlineData("=NUMBERVALUE(\"1,23\",\"X\",\",\")", 123)]
    public void OrdinaryNumericSyntaxSurvivesUnusedSeparators(string formula, double expected)
    {
        var result = new FormulaEvaluator().Evaluate(formula, new Sheet(SheetId.New(), "S"));
        Assert.Equal(expected, Assert.IsType<NumberValue>(result).Value, 12);
    }

    [Theory]
    [InlineData("=NUMBERVALUE(\"1,23.5\",\"X\",\"Y\")")]
    [InlineData("=NUMBERVALUE(\"1,234.5\",\",\",\"X\")")]
    [InlineData("=NUMBERVALUE(\"1.234,5\",\".\",\"X\")")]
    [InlineData("=NUMBERVALUE(\"3.5.6\",\"X\",\"Y\")")]
    public void InvalidNumericGroupingStillReturnsValueError(string formula)
    {
        var result = new FormulaEvaluator().Evaluate(formula, new Sheet(SheetId.New(), "S"));
        Assert.Equal(ErrorValue.Value, result);
    }
}
