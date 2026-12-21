using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class QualifiedLetNameTests
{
    [Theory]
    [InlineData("=LET(Rate,7,Rate)", 7)]
    [InlineData("=LET(Rate,7,Sheet2!Rate)", 42)]
    [InlineData("=LET(Rate,7,SUM(Sheet2!Rate))", 42)]
    [InlineData("=LET(Rate,7,SUBTOTAL(9,Sheet2!Rate))", 42)]
    [InlineData("=LET(Rate,7,ROW(Sheet2!Rate))", 3)]
    [InlineData("=LET(Rate,7,SUMIF(Sheet2!Rate,42,Sheet2!Rate))", 42)]
    [InlineData("=SUM(Sheet2!Rate)", 42)]
    public void QualifiedNamesUseSheetScopeEvenInsideLet(string formula, double expected)
    {
        var workbook = new Workbook("Test");
        var first = workbook.AddSheet("Sheet1");
        var second = workbook.AddSheet("Sheet2");
        var global = new CellAddress(first.Id, 1, 1);
        var local = new CellAddress(second.Id, 3, 1);
        first.SetCell(global, new NumberValue(10));
        second.SetCell(local, new NumberValue(42));
        workbook.DefineNamedRange("Rate", new GridRange(global, global));
        workbook.DefineNamedRange("Rate", new GridRange(local, local), metadata: null, scopeSheetId: second.Id);

        var result = new FormulaEvaluator().Evaluate(formula, first, workbook);
        // A one-cell reference can remain a RangeValue until its caller scalarizes it.
        (result is RangeValue range ? range.At(1, 1) : result).Should().Be(new NumberValue(expected));
    }
}
