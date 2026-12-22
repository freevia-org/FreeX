using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class SumproductScalarParityTests
{
    [Theory]
    [InlineData("=SUMPRODUCT(TRUE,2)", 0)]
    [InlineData("=SUMPRODUCT(\"2\",3)", 0)]
    [InlineData("=SUMPRODUCT(--TRUE,2)", 2)]
    [InlineData("=SUMPRODUCT(A1,2)", 6)]
    [InlineData("=SUMPRODUCT(A2,2)", 0)]
    public void ScalarArguments_MatchExcel(string formula, double expected)
    {
        var sheet = new Sheet(SheetId.New(), "S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new NumberValue(3)));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), Cell.FromValue(new BoolValue(true)));
        new FormulaEvaluator().Evaluate(formula, sheet).Should().Be(new NumberValue(expected));
    }
}
