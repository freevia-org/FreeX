using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class TextSplitDelimiterPriorityTests
{
    private readonly FormulaEvaluator _evaluator = new();

    [Theory]
    [InlineData("=TEXTSPLIT(\"a;b;c\",\";\",\";\")", "a", "b", "c")]
    [InlineData("=TEXTSPLIT(\"a||b|c\",\"|\",\"||\")", "a", "", "b", "c")]
    [InlineData("=TEXTSPLIT(\"a,b;c\",{\",\",\";\"},\";\")", "a", "b", "c")]
    public void ColumnsTakePriorityAtTheSamePosition(string formula, params string[] expected)
    {
        var result = _evaluator.Evaluate(formula, new Workbook("Test").AddSheet("Data"))
            .Should().BeOfType<RangeValue>().Subject;

        result.RowCount.Should().Be(1);
        result.ColCount.Should().Be(expected.Length);
        for (var i = 0; i < expected.Length; i++)
            result.At(1, i + 1).Should().Be(new TextValue(expected[i]));
    }

    [Fact]
    public void EarlierRowDelimiterStillSplitsBeforeLaterColumnDelimiter()
    {
        var result = _evaluator.Evaluate("=TEXTSPLIT(\"a||b|c\",\"||\",\"|\")", new Workbook("Test").AddSheet("Data"))
            .Should().BeOfType<RangeValue>().Subject;

        result.RowCount.Should().Be(2);
        result.ColCount.Should().Be(2);
        result.At(1, 1).Should().Be(new TextValue("a"));
        result.At(1, 2).Should().Be(new TextValue("b"));
        result.At(2, 1).Should().Be(new TextValue("c"));
        result.At(2, 2).Should().Be(ErrorValue.NA);
    }
}
