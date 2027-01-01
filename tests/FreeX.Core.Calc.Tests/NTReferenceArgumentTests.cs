using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

// N and T take a reference. Given a range of cells they read its first cell, so a dynamic
// =N(A1:A3) is one value with no spill, and a legacy array {=N(A1:A3)} gives that value in every
// cell. FreeX took the range item by item and spilled a column. An array value ({1,2}, A1:A3*1)
// is still taken item by item. Measured in Excel 365 with A1 = 5, A2 = "x", A3 = TRUE,
// B1 = 1/0, B2 = "y".
public class NTReferenceArgumentTests
{
    [Theory]
    [InlineData("N(A1:A3)", 5.0)]
    [InlineData("N(A2:A3)", 0.0)]
    [InlineData("N(A1:B3)", 5.0)]
    [InlineData("N(Z1:Z3)", 0.0)]
    [InlineData("N((A1:A3,B1))", 5.0)]
    [InlineData("N(INDEX(A1:A3,0))", 5.0)]
    [InlineData("N(OFFSET(A1,0,0,3,1))", 5.0)]
    public void N_OfARange_IsItsFirstCellWithNoSpill(string formula, double expected)
    {
        var (sheet, at) = Evaluate(formula);

        sheet.GetValue(at(1, 5)).Should().Be(new NumberValue(expected));
        sheet.GetValue(at(2, 5)).Should().BeOfType<BlankValue>();
    }

    [Theory]
    [InlineData("T(A1:A3)", "")]
    [InlineData("T(A2:A3)", "x")]
    [InlineData("T(B2:C2)", "y")]
    public void T_OfARange_IsItsFirstCellWithNoSpill(string formula, string expected)
    {
        var (sheet, at) = Evaluate(formula);

        sheet.GetValue(at(1, 5)).Should().Be(new TextValue(expected));
        sheet.GetValue(at(2, 5)).Should().BeOfType<BlankValue>();
    }

    [Theory]
    [InlineData("N(B1:B2)")]
    [InlineData("T(B1:B2)")]
    public void AnErrorInTheFirstCell_IsTheResult(string formula)
    {
        var (sheet, at) = Evaluate(formula);

        sheet.GetValue(at(1, 5)).Should().Be(ErrorValue.DivByZero);
        sheet.GetValue(at(2, 5)).Should().BeOfType<BlankValue>();
    }

    [Fact]
    public void AnArrayValue_IsStillTakenItemByItem()
    {
        var (sheet, at) = Evaluate("N(A1:A3*1)");

        sheet.GetValue(at(1, 5)).Should().Be(new NumberValue(5));
        sheet.GetValue(at(2, 5)).Should().Be(ErrorValue.Value);
        sheet.GetValue(at(3, 5)).Should().Be(new NumberValue(1));

        // IFERROR gives values, not a reference, so N takes them one by one.
        var (values, atValues) = Evaluate("N(IFERROR(A1:A3,0))");
        values.GetValue(atValues(1, 5)).Should().Be(new NumberValue(5));
        values.GetValue(atValues(2, 5)).Should().Be(new NumberValue(0));
        values.GetValue(atValues(3, 5)).Should().Be(new NumberValue(1));

        var (constant, atConstant) = Evaluate("N({1,2})");
        constant.GetValue(atConstant(1, 5)).Should().Be(new NumberValue(1));
        constant.GetValue(atConstant(1, 6)).Should().Be(new NumberValue(2));
    }

    private static (Sheet Sheet, Func<uint, uint, CellAddress> At) Evaluate(string formula)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        CellAddress At(uint row, uint column) => new(sheet.Id, row, column);
        sheet.SetCell(At(1, 1), Cell.FromValue(new NumberValue(5)));
        sheet.SetCell(At(2, 1), Cell.FromValue(new TextValue("x")));
        sheet.SetCell(At(3, 1), Cell.FromValue(new BoolValue(true)));
        sheet.SetCell(At(1, 2), Cell.FromFormula("1/0"));
        sheet.SetCell(At(2, 2), Cell.FromValue(new TextValue("y")));
        var cell = Cell.FromFormula(formula);
        cell.ArrayMode = FormulaArrayMode.Dynamic;
        sheet.SetCell(At(1, 5), cell);
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);
        return (sheet, At);
    }
}
