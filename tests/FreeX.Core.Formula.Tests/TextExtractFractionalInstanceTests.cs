using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class TextExtractFractionalInstanceTests
{
    [Theory]
    [InlineData("=TEXTBEFORE(\"a,b,c\",\",\",-1.1)", "a")]
    [InlineData("=TEXTBEFORE(\"a,b,c\",\",\",-0.1)", "a,b")]
    [InlineData("=TEXTAFTER(\"a,b,c\",\",\",-1.1)", "b,c")]
    [InlineData("=TEXTAFTER(\"a,b,c\",\",\",-0.1)", "c")]
    [InlineData("=TEXTBEFORE(\"a,b,c\",\",\",1.9)", "a")]
    public void InstanceNumber_FloorsBeforeSelectingDelimiter(string formula, string expected)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new TextValue(expected));
    }

    [Fact]
    public void PositiveFractionBelowOne_ReturnsValueError()
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate("=TEXTBEFORE(\"a,b,c\",\",\",0.9)", sheet, workbook)
            .Should().Be(ErrorValue.Value);
    }
}
