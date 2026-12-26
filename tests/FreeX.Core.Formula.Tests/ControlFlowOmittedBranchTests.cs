using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class ControlFlowOmittedBranchTests
{
    private readonly FormulaEvaluator _evaluator = new();

    [Theory]
    [InlineData("=IF(TRUE,,1)&\"x\"", "x")]
    [InlineData("=IF(FALSE,1,)&\"x\"", "x")]
    [InlineData("=CHOOSE(1,,2)&\"x\"", "x")]
    [InlineData("=IFS(TRUE,,FALSE,1)&\"x\"", "0x")]
    [InlineData("=SWITCH(1,1,,\"default\")&\"x\"", "0x")]
    [InlineData("=IF(TRUE,A1,1)&\"x\"", "x")]
    [InlineData("=CHOOSE(1,A1,2)&\"x\"", "x")]
    [InlineData("=IFS(TRUE,A1,FALSE,1)&\"x\"", "x")]
    public void SelectedBranch_ConcatenationMatchesExcel(string formula, string expected)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        _evaluator.Evaluate(formula, sheet, workbook).Should().Be(new TextValue(expected));
    }

    [Theory]
    [InlineData("=ISBLANK(IF(TRUE,,1))")]
    [InlineData("=ISBLANK(IF(TRUE,A1,1))")]
    public void If_SelectedBlankRemainsBlankInNestedExpression(string formula)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        _evaluator.Evaluate(formula, sheet, workbook).Should().Be(new BoolValue(true));
    }

    [Theory]
    [InlineData("=IF(TRUE,1,1/0)")]
    [InlineData("=CHOOSE(1,1,1/0)")]
    public void UnselectedError_RemainsUnevaluated(string formula)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        _evaluator.Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(1));
    }
}
