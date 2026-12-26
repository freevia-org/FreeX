using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class IndirectStyleCoercionTests
{
    private readonly FormulaEvaluator _evaluator = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Data");

    public IndirectStyleCoercionTests() =>
        _sheet.SetCell(new CellAddress(_sheet.Id, 2, 1), new NumberValue(42));

    [Theory]
    [InlineData("=INDIRECT(\"A2\")")]
    [InlineData("=INDIRECT(\"A2\",TRUE)")]
    [InlineData("=INDIRECT(\"A2\",\"TRUE\")")]
    [InlineData("=INDIRECT(\"A2\",1)")]
    [InlineData("=INDIRECT(\"R2C1\",FALSE)")]
    [InlineData("=INDIRECT(\"R2C1\",\"FALSE\")")]
    [InlineData("=INDIRECT(\"R2C1\",A3)")]
    [InlineData("=INDIRECT(\"R2C1\",)")]
    [InlineData("=SUM(INDIRECT(\"R2C1\",\"FALSE\"))")]
    [InlineData("=SUM(INDIRECT(\"R2C1\",A3))")]
    public void LogicalStyleArgumentsResolveTheExpectedReference(string formula) =>
        Assert.Equal(new NumberValue(42), _evaluator.Evaluate(formula, _sheet));

    [Theory]
    [InlineData("=INDIRECT(\"A2\",)", "#REF!")]
    [InlineData("=INDIRECT(\"A2\",A3)", "#REF!")]
    [InlineData("=INDIRECT(\"A2\",\"FALSE\")", "#REF!")]
    [InlineData("=INDIRECT(\"A2\",\"0\")", "#VALUE!")]
    [InlineData("=INDIRECT(\"A2\",\"\")", "#VALUE!")]
    [InlineData("=INDIRECT(\"A2\",\"bad\")", "#VALUE!")]
    [InlineData("=INDIRECT(\"A2\",1/0)", "#DIV/0!")]
    [InlineData("=INDIRECT(NA(),1/0)", "#N/A")]
    public void InvalidOrFalseStyleArgumentsMatchExcel(string formula, string expected) =>
        Assert.Equal(expected, Assert.IsType<ErrorValue>(_evaluator.Evaluate(formula, _sheet)).Code);
}
