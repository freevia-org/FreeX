using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public sealed class IndexMultiAreaReferenceTests
{
    private static (Workbook Workbook, Sheet Sheet) CreateWorkbook()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Data");
        void Set(uint row, uint col, double value) => sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(value));
        Set(1, 1, 10);
        Set(2, 2, 20);
        Set(8, 1, 80);
        Set(9, 2, 1.25);
        Set(10, 2, 2.5);
        workbook.AddSheet("Other");
        return (workbook, sheet);
    }

    [Theory]
    [InlineData("=INDEX((A1:C6,A8:C11),2,2,2)", 1.25)]
    [InlineData("=INDEX((A1:C6,A8:C11),2,2,1)", 20)]
    [InlineData("=INDEX((A1:C6,A8:C11),2,2)", 20)]
    [InlineData("=INDEX((Data!A1:C6,Data!A8:C11),3,2,2)", 2.5)]
    public void SelectsTheRequestedArea(string formula, double expected)
    {
        // Microsoft’s INDEX reference-form example selects the second nonadjacent area.
        var (workbook, sheet) = CreateWorkbook();
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void ZeroRowReturnsColumnFromSelectedArea()
    {
        var (workbook, sheet) = CreateWorkbook();
        new FormulaEvaluator().Evaluate("=SUM(INDEX((A1:C6,A8:C11),0,2,2))", sheet, workbook)
            .Should().Be(new NumberValue(3.75));
    }

    [Theory]
    [InlineData("=INDEX((A1:C6,A8:C11),2,2,3)", "ref")]
    [InlineData("=INDEX((A1:C6,A8:C11),2,2,0)", "value")]
    [InlineData("=INDEX((Data!A1,Other!A1),1,1,2)", "value")]
    public void RejectsInvalidAreaOrMultipleSheets(string formula, string error)
    {
        var (workbook, sheet) = CreateWorkbook();
        new FormulaEvaluator().Evaluate(formula, sheet, workbook)
            .Should().Be(error == "ref" ? ErrorValue.Ref : ErrorValue.Value);
    }
}
