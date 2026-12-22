using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class LcmArgumentValidationTests
{
    [Theory]
    [InlineData("=LCM(0,-1)", "#NUM!")]
    [InlineData("=LCM(2,0,-1)", "#NUM!")]
    [InlineData("=LCM(0,{1,-1})", "#NUM!")]
    [InlineData("=LCM(0,NA())", "#N/A")]
    [InlineData("=LCM(0,-1,NA())", "#N/A")]
    [InlineData("=LCM(0,{1,#N/A})", "#N/A")]
    [InlineData("=LCM(0,\"x\")", "#VALUE!")]
    [InlineData("=LCM(0,TRUE)", "#VALUE!")]
    [InlineData("=LCM(TRUE,2)", "#VALUE!")]
    public void InvalidArguments_AreNotHiddenByZero(string formula, string code)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        var expected = code switch
        {
            "#NUM!" => ErrorValue.Num,
            "#N/A" => ErrorValue.NA,
            _ => ErrorValue.Value
        };
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(expected);
    }

    [Theory]
    [InlineData("=LCM(0,0,3)", 0)]
    [InlineData("=LCM(4,6)", 12)]
    [InlineData("=LCM(\"2\",3)", 6)]
    public void ValidArguments_RetainTheirResults(string formula, int expected)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }
}
