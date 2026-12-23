using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class ConditionalAggregationErrorTokenTests
{
    [Theory]
    [InlineData("#NULL!")]
    [InlineData("#DIV/0!")]
    [InlineData("#VALUE!")]
    [InlineData("#REF!")]
    [InlineData("#NAME?")]
    [InlineData("#NUM!")]
    [InlineData("#N/A")]
    public void ErrorTokens_MatchErrorsRatherThanIdenticallySpelledText(string code)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new ErrorValue(code));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue(code));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), code == "#N/A" ? ErrorValue.DivByZero : ErrorValue.NA);
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new NumberValue(1));
        for (uint row = 1; row <= 4; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("=" + code.ToLowerInvariant()));

        var evaluator = new FormulaEvaluator();
        foreach (var criterion in new[] { $"\"{code}\"", "C1" })
        {
            evaluator.Evaluate($"=COUNTIF(A1:A4,{criterion})", sheet, workbook).Should().Be(new NumberValue(1));
            evaluator.Evaluate($"=SUMIF(A1:A4,{criterion},B1:B4)", sheet, workbook).Should().Be(new NumberValue(10));
            evaluator.Evaluate($"=AVERAGEIF(A1:A4,{criterion},B1:B4)", sheet, workbook).Should().Be(new NumberValue(10));
        }

        var notEqual = $"\"<>{code.ToLowerInvariant()}\"";
        evaluator.Evaluate($"=COUNTIF(A1:A4,{notEqual})", sheet, workbook).Should().Be(new NumberValue(3));
        evaluator.Evaluate($"=SUMIF(A1:A4,{notEqual},B1:B4)", sheet, workbook).Should().Be(new NumberValue(90));
        evaluator.Evaluate($"=AVERAGEIF(A1:A4,{notEqual},B1:B4)", sheet, workbook).Should().Be(new NumberValue(30));
    }

    [Fact]
    public void ErrorTokenInequality_IncludesPhysicalBlanks()
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), ErrorValue.NA);
        var evaluator = new FormulaEvaluator();
        evaluator.Evaluate("=COUNTIF(A1:A2,\"<>#N/A\")", sheet, workbook).Should().Be(new NumberValue(1));
        evaluator.Evaluate("=COUNTIF(A1:A2,NA())", sheet, workbook).Should().Be(new NumberValue(1));
    }
}
