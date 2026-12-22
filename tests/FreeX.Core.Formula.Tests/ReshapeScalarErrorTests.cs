using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class ReshapeScalarErrorTests
{
    [Theory]
    [InlineData("=TOCOL(NA(),2)")]
    [InlineData("=TOROW(NA(),3)")]
    [InlineData("=TOCOL(IF(TRUE,NA()),2)")]
    public void ScalarError_IsPropagatedEvenWhenIgnoringErrors(string formula)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.NA);
    }

    [Theory]
    [InlineData("=TOCOL(B2:B2,2)")]
    [InlineData("=TOROW(B2:B2,3)")]
    [InlineData("=TOCOL(A2:A2,1)")]
    public void AllSkippedReferenceElements_ReturnCalc(string formula)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), ErrorValue.NA);
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Calc);
    }
}
