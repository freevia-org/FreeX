using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class CellSelectedReferenceTests
{
    [Fact]
    public void OmittedReference_UsesViewSelectionAcrossSheets()
    {
        var workbook = new Workbook();
        var formulaSheet = workbook.AddSheet("Formula");
        var selectedSheet = workbook.AddSheet("Selected");
        selectedSheet.SetCell(new CellAddress(selectedSheet.Id, 4, 2), Cell.FromValue(new NumberValue(42)));
        var options = new FormulaEvaluationOptions(null, null, false)
        {
            SelectedCell = new CellAddress(selectedSheet.Id, 4, 2)
        };
        var evaluator = new FormulaEvaluator();
        evaluator.Evaluate("=CELL(\"address\")", formulaSheet, workbook, evaluationOptions: options)
            .Should().Be(new TextValue("Selected!$B$4"));
        evaluator.Evaluate("=CELL(\"contents\")", formulaSheet, workbook, evaluationOptions: options)
            .Should().Be(new NumberValue(42));
        evaluator.Evaluate("=CELL(\"row\",A2)", formulaSheet, workbook, evaluationOptions: options)
            .Should().Be(new NumberValue(2));
    }

    [Fact]
    public void MissingViewSelection_FallsBackToFormulaCell()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate("=CELL(\"address\")", sheet, workbook)
            .Should().Be(new TextValue("$A$1"));
    }
}
