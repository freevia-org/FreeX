using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class FrequencyBinErrorTests
{
    [Theory]
    [InlineData("=FREQUENCY({1,2,3},{2,#N/A})", 2, 1)]
    [InlineData("=FREQUENCY({1,2,3},{#N/A,2})", 2, 1)]
    [InlineData("=FREQUENCY({-2,-1,0,1,2},{#N/A,\"x\"})", 3, 2)]
    [InlineData("=FREQUENCY({-2,-1,0,1,2},\"2\")", 3, 2)]
    public void NonnumericBins_AreIgnoredOrUseZeroBoundary(string formula, double first, double second)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var result = new FormulaEvaluator().Evaluate(formula, sheet, workbook)
            .Should().BeOfType<RangeValue>().Subject;
        result.RowCount.Should().Be(2);
        result.Cells[0, 0].Should().Be(new NumberValue(first));
        result.Cells[1, 0].Should().Be(new NumberValue(second));
    }

    [Fact]
    public void ErrorReferenceInBins_IsIgnoredButDirectErrorPropagates()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(ErrorValue.NA));
        var evaluator = new FormulaEvaluator();
        var result = evaluator.Evaluate("=FREQUENCY({-1,1},A1)", sheet, workbook)
            .Should().BeOfType<RangeValue>().Subject;
        result.Cells[0, 0].Should().Be(new NumberValue(1));
        result.Cells[1, 0].Should().Be(new NumberValue(1));
        evaluator.Evaluate("=FREQUENCY({-1,1},NA())", sheet, workbook).Should().Be(ErrorValue.NA);
        evaluator.Evaluate("=FREQUENCY(A1,{0})", sheet, workbook).Should().Be(ErrorValue.NA);
    }
}
