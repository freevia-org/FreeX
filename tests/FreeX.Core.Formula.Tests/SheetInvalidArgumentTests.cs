using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class SheetInvalidArgumentTests
{
    [Theory]
    [InlineData("=SHEET(1)")]
    [InlineData("=SHEET(TRUE)")]
    [InlineData("=SHEETS(1)")]
    [InlineData("=SHEETS(\"a\")")]
    [InlineData("=SHEETS({1,2})")]
    public void NonReferenceScalar_ReturnsNotAvailable(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.NA);
    }

    [Theory]
    [InlineData("=SHEET(NA())")]
    [InlineData("=SHEETS(NA())")]
    public void ErrorArgument_Propagates(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.NA);
    }
}
