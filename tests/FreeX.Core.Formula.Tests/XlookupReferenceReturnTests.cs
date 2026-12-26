using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class XlookupReferenceReturnTests
{
    [Theory]
    [InlineData("=ISREF(XLOOKUP(\"b\",A1:A3,B1:B3))", true)]
    [InlineData("=ISBLANK(XLOOKUP(\"b\",A1:A3,B1:B3))", true)]
    [InlineData("=ISREF(XLOOKUP(\"a\",A1:A3,B1:B3))", true)]
    [InlineData("=ISREF(XLOOKUP(\"z\",A1:A3,B1:B3,42))", false)]
    [InlineData("=ISREF(XLOOKUP(\"z\",A1:A3,B1:B3,D1))", true)]
    [InlineData("=ISREF(XLOOKUP(\"z\",A1:A3,B1:B3,INDEX(D1:D2,1)))", true)]
    [InlineData("=ISREF(XLOOKUP(\"z\",A1:A3,B1:B3,IF(TRUE,D1,D2)))", true)]
    [InlineData("=ISREF(XLOOKUP(NA(),A1:A3,B1:B3,D1))", false)]
    [InlineData("=ISREF(XLOOKUP(\"a\",A1:A3,B1:B3,NA()))", true)]
    [InlineData("=ISREF(XLOOKUP(\"a\",A1:A3,B1:B3+0))", false)]
    public void ReferenceConsumers_ObserveSelectedReference(string formula, bool expected)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("a"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("b"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("a"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(30));
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new BoolValue(expected));
    }

    [Fact]
    public void ReferenceConsumers_UseMatchedRowAndReverseSearch()
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("a"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("b"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("a"));
        var evaluator = new FormulaEvaluator();
        evaluator.Evaluate("=ROW(XLOOKUP(\"b\",A1:A3,B1:B3))", sheet, workbook).Should().Be(new NumberValue(2));
        evaluator.Evaluate("=ROW(XLOOKUP(\"a\",A1:A3,B1:B3,,0,-1))", sheet, workbook).Should().Be(new NumberValue(3));
        evaluator.Evaluate("=ROW(XLOOKUP(\"z\",A1:A3,B1:B3,D2))", sheet, workbook).Should().Be(new NumberValue(2));
    }
}
