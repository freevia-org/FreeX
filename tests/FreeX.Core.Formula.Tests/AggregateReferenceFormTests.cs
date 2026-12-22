using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class AggregateReferenceFormTests
{
    [Theory]
    [InlineData("=AGGREGATE(9,0,{1,2,3})")]
    [InlineData("=AGGREGATE(9,0,10)")]
    [InlineData("=AGGREGATE(9,4,A2:A3+0)")]
    [InlineData("=AGGREGATE(12,0,{1,2})")]
    [InlineData("=AGGREGATE(13,0,{1,1})")]
    public void ReferenceForm_RejectsComputedValues(string formula)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(20));
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=AGGREGATE(9,0,A2,A3)")]
    [InlineData("=AGGREGATE(9,0,IF(TRUE,A2:A3,0))")]
    [InlineData("=AGGREGATE(14,3,{10,20},1)")]
    public void ReferenceAndArrayForms_RetainSupportedInputs(string formula)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(20));
        var expected = formula.StartsWith("=AGGREGATE(14") ? 20d : 30d;
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }
}
