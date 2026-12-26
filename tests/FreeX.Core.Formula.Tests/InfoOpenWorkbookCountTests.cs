using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class InfoOpenWorkbookCountTests
{
    [Fact]
    public void Numfile_UsesApplicationCountWhenProvided()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var options = new FormulaEvaluationOptions(null, null, false) { OpenWorkbookSheetCount = 5 };
        new FormulaEvaluator().Evaluate("=INFO(\"numfile\")", sheet, workbook, evaluationOptions: options)
            .Should().Be(new NumberValue(5));
    }

    [Fact]
    public void Numfile_FallsBackToWorkbookWithoutApplicationContext()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        workbook.AddSheet("Sheet2");
        new FormulaEvaluator().Evaluate("=INFO(\"numfile\")", sheet, workbook)
            .Should().Be(new NumberValue(2));
    }
}
