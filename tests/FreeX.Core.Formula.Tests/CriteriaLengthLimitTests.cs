using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class CriteriaLengthLimitTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=COUNTIF(A1,C1)", 1)]
    [InlineData("=COUNTIFS(A1,C1)", 1)]
    [InlineData("=SUMIF(A1,C1,B1)", 7)]
    [InlineData("=SUMIFS(B1,A1,C1)", 7)]
    [InlineData("=AVERAGEIF(A1,C1,B1)", 7)]
    [InlineData("=AVERAGEIFS(B1,A1,C1)", 7)]
    [InlineData("=MAXIFS(B1,A1,C1)", 7)]
    [InlineData("=MINIFS(B1,A1,C1)", 7)]
    [InlineData("=COUNTIFS(B1,7,A1,C1)", 1)]
    [InlineData("=SUMIFS(B1,B1,7,A1,C1)", 7)]
    [InlineData("=AVERAGEIFS(B1,B1,7,A1,C1)", 7)]
    [InlineData("=MAXIFS(B1,B1,7,A1,C1)", 7)]
    [InlineData("=MINIFS(B1,B1,7,A1,C1)", 7)]
    public void ReferencedCriteria_EnforceLengthLimit(string formula, double expected)
    {
        var sheet = CreateSheet(255);
        _eval.Evaluate(formula, sheet).Should().Be(new NumberValue(expected));
        foreach (var length in new[] { 256, 300 })
            _eval.Evaluate(formula, CreateSheet(length)).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=COUNTIF(A1,REPT(\"x\",N))", 1)]
    [InlineData("=COUNTIFS(A1,REPT(\"x\",N))", 1)]
    [InlineData("=SUMIF(A1,REPT(\"x\",N),B1)", 7)]
    [InlineData("=SUMIFS(B1,A1,REPT(\"x\",N))", 7)]
    [InlineData("=AVERAGEIF(A1,REPT(\"x\",N),B1)", 7)]
    [InlineData("=AVERAGEIFS(B1,A1,REPT(\"x\",N))", 7)]
    [InlineData("=MAXIFS(B1,A1,REPT(\"x\",N))", 7)]
    [InlineData("=MINIFS(B1,A1,REPT(\"x\",N))", 7)]
    [InlineData("=COUNTIF(A1,REPT(\"x\",N-1)&\"x\")", 1)]
    [InlineData("=COUNTIF(A1,REPT(\"x\",N-1)&\"*\")", 1)]
    public void ExpressionCriteria_EnforceLengthLimit(string template, double expected)
    {
        foreach (var length in new[] { 255, 256, 300 })
        {
            // Replace only the placeholder, leaving function names intact.
            var formula = template.Replace(",N)", "," + length + ")", StringComparison.Ordinal)
                .Replace("N-", length + "-", StringComparison.Ordinal);
            var result = _eval.Evaluate(formula, CreateSheet(length));
            if (length == 255)
                result.Should().Be(new NumberValue(expected));
            else
                result.Should().Be(ErrorValue.Value);
        }
    }

    [Fact]
    public void ComparisonOperator_CountsTowardCriterionLength()
    {
        const string formula = "=COUNTIF(A1,\"=\"&A1)";
        _eval.Evaluate(formula, CreateSheet(254)).Should().Be(new NumberValue(1));
        _eval.Evaluate(formula, CreateSheet(255)).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=COUNTIF(A1,C1)", 1)]
    [InlineData("=COUNTIFS(A1,C1)", 1)]
    [InlineData("=SUMIF(A1,C1,B1)", 7)]
    [InlineData("=SUMIFS(B1,A1,C1)", 7)]
    [InlineData("=AVERAGEIF(A1,C1,B1)", 7)]
    [InlineData("=AVERAGEIFS(B1,A1,C1)", 7)]
    [InlineData("=MAXIFS(B1,A1,C1)", 7)]
    [InlineData("=MINIFS(B1,A1,C1)", 7)]
    public void SupplementaryCharacters_CountUtf16UnitsForLimit(string formula, double expected)
    {
        _eval.Evaluate(formula, CreateSheet(string.Concat(Enumerable.Repeat("😀", 127))))
            .Should().Be(new NumberValue(expected));
        _eval.Evaluate(formula, CreateSheet(string.Concat(Enumerable.Repeat("😀", 128))))
            .Should().Be(ErrorValue.Value);
    }

    private static Sheet CreateSheet(int length) => CreateSheet(new string('x', length));

    private static Sheet CreateSheet(string criterion)
    {
        var sheet = new Sheet(SheetId.New(), "S");
        var text = new TextValue(criterion);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), text);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(7));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), text);
        return sheet;
    }
}
