using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class CellBlankContentsTests
{
    [Fact]
    public void ContentsOfEmptyCell_IsNumericZero_WhileTypeRemainsBlank()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var evaluator = new FormulaEvaluator();
        evaluator.Evaluate("=CELL(\"contents\",A1)", sheet, workbook).Should().Be(new NumberValue(0));
        evaluator.Evaluate("=CELL(\"type\",A1)", sheet, workbook).Should().Be(new TextValue("b"));
    }

    [Fact]
    public void ContentsOfErrorCell_PropagatesError_WhileTypeIsValue()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(ErrorValue.NA));
        var evaluator = new FormulaEvaluator();
        evaluator.Evaluate("=CELL(\"contents\",A1)", sheet, workbook).Should().Be(ErrorValue.NA);
        evaluator.Evaluate("=CELL(\"type\",A1)", sheet, workbook).Should().Be(new TextValue("v"));
    }
}
