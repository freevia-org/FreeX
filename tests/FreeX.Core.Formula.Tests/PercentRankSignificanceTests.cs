using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class PercentRankSignificanceTests
{
    [Theory]
    [InlineData("PERCENTRANK")]
    [InlineData("PERCENTRANK.INC")]
    [InlineData("PERCENTRANK.EXC")]
    public void BlankSignificanceReference_IsZeroRatherThanDefault(string function)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var evaluator = new FormulaEvaluator();
        evaluator.Evaluate($"={function}({{1,2,3,4}},2.5,B1)", sheet, workbook)
            .Should().Be(ErrorValue.Num);
        evaluator.Evaluate($"={function}({{1,2,3,4}},2.5)", sheet, workbook)
            .Should().Be(new NumberValue(0.5));
        evaluator.Evaluate($"={function}({{1,2,3,4}},2.2,2)", sheet, workbook)
            .Should().BeOfType<NumberValue>();
    }

    [Theory]
    [InlineData("PERCENTRANK.INC")]
    [InlineData("PERCENTRANK.EXC")]
    public void ExplicitZeroSignificance_IsInvalid(string function)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate($"={function}({{1,2,3}},2,0)", sheet, workbook)
            .Should().Be(ErrorValue.Num);
    }
}
