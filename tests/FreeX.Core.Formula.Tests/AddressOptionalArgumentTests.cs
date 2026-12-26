using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class AddressOptionalArgumentTests
{
    private readonly FormulaEvaluator _evaluator = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Data");

    [Theory]
    [InlineData("=ADDRESS(1,1,,FALSE)", "R1C1")]
    [InlineData("=ADDRESS(1,1,,,)", "$A$1")]
    [InlineData("=ADDRESS(1,1,1,)", "$A$1")]
    [InlineData("=ADDRESS(1,1,1,A1)", "R1C1")]
    [InlineData("=ADDRESS(1,1,1,\"TRUE\")", "$A$1")]
    [InlineData("=ADDRESS(1,1,1,\"false\")", "R1C1")]
    [InlineData("=ADDRESS(1,1,1,TRUE,\"\")", "!$A$1")]
    [InlineData("=ADDRESS(1,1,1,TRUE,A1)", "!$A$1")]
    [InlineData("=ADDRESS(1,1,1,TRUE,)", "$A$1")]
    [InlineData("=ADDRESS(1,1,1,TRUE,FALSE)", "'FALSE'!$A$1")]
    public void OptionalArgumentsMatchExcel(string formula, string expected) =>
        Assert.Equal(new TextValue(expected), _evaluator.Evaluate(formula, _sheet));

    [Theory]
    [InlineData("=ADDRESS(1,1,A1)")]
    [InlineData("=ADDRESS(1,1,1,\"0\")")]
    [InlineData("=ADDRESS(1,1,1,\"\")")]
    [InlineData("=ADDRESS(1,1,1,\"invalid\")")]
    public void InvalidOptionalArgumentsReturnValueError(string formula) =>
        Assert.Equal(ErrorValue.Value, _evaluator.Evaluate(formula, _sheet));
}