using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class AddressCoordinateCoercionTests
{
    private readonly FormulaEvaluator _evaluator = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Data");

    [Theory]
    [InlineData("=ADDRESS(\"foo\",1)", "#VALUE!")]
    [InlineData("=ADDRESS(1,\"\")", "#VALUE!")]
    [InlineData("=ADDRESS(\"foo\",1/0)", "#VALUE!")]
    [InlineData("=ADDRESS(1/0,\"foo\")", "#DIV/0!")]
    [InlineData("=ADDRESS(0,1/0)", "#DIV/0!")]
    [InlineData("=ADDRESS(0,NA(),\"foo\")", "#N/A")]
    [InlineData("=ADDRESS(1,1,\"foo\",1/0)", "#VALUE!")]
    [InlineData("=ADDRESS(1,1,0,1/0)", "#DIV/0!")]
    [InlineData("=ADDRESS(1,1,1,\"bad\",NA())", "#VALUE!")]
    [InlineData("=ADDRESS(1,1,0,\"bad\",NA())", "#VALUE!")]
    public void CoercionAndErrorsFollowExcelArgumentOrder(string formula, string expected) =>
        Assert.Equal(expected, Assert.IsType<ErrorValue>(_evaluator.Evaluate(formula, _sheet)).Code);

    [Theory]
    [InlineData("=ADDRESS(1.9,2.9)", "$B$1")]
    [InlineData("=ADDRESS(\"2.5\",1)", "$A$2")]
    [InlineData("=ADDRESS(\"1e2\",1)", "$A$100")]
    [InlineData("=ADDRESS(TRUE,TRUE)", "$A$1")]
    [InlineData("=ADDRESS(1048576.9,16384.9)", "$XFD$1048576")]
    public void NumericCoordinatesTruncateAfterCoercion(string formula, string expected) =>
        Assert.Equal(new TextValue(expected), _evaluator.Evaluate(formula, _sheet));
}
