using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Calc.Tests;

/// <summary>
/// A legacy (non-array) formula intersects a range passed to a value parameter with the formula's
/// own row or column, and shows the first element of an array result. Expectations come from Excel's
/// cached results in Apache POI's FormulaEvalTestData workbooks (ISBLANK(J14:K14), ROW(C11:C14),
/// COLUMN(B11:D11), LEN(H11:J11), EXACT(J9:L9,K9) ...) and Excel's documented @ rules.
/// </summary>
public class LegacyImplicitIntersectionArgumentTests
{
    // H1:J1 = "a","bb","Ccc"; H2:J2 = 1.5,-2.25,9. Formulas go in column J (on the vectors' axis).
    private static (Workbook wb, Sheet sheet) Setup()
    {
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");
        string[] text = ["a", "bb", "Ccc"];
        double[] numbers = [1.5, -2.25, 9];
        for (uint i = 0; i < 3; i++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, 1, 8 + i), Cell.FromValue(new TextValue(text[i])));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 8 + i), Cell.FromValue(new NumberValue(numbers[i])));
        }
        return (wb, sheet);
    }

    private static ScalarValue Recalc(string formula, uint row = 10, uint col = 10, FormulaArrayMode mode = FormulaArrayMode.Implicit)
    {
        var (wb, sheet) = Setup();
        var cell = Cell.FromFormula(formula);
        cell.ArrayMode = mode;
        sheet.SetCell(new CellAddress(sheet.Id, row, col), cell);
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(wb);
        return sheet.GetCell(row, col)!.Value;
    }

    [Theory]
    [InlineData("LEN(H1:J1)", 3d)]
    [InlineData("DATE(2020,H2:J2,1)", 44075d)]
    [InlineData("COUNTIF(H2:J2,H2:J2)", 1d)]
    [InlineData("SUMIF(H2:J2,H2:J2)", 9d)]
    [InlineData("MATCH(H2:J2,H2:J2,0)", 3d)]
    [InlineData("HLOOKUP(H2:J2,H2:J2,1,FALSE)", 9d)]
    [InlineData("ABS(H2:J2)", 9d)]
    [InlineData("SUM(H2:J2)", 8.25d)]
    [InlineData("ROWS(H2:J2)", 1d)]
    public void ValueParameter_IntersectsTheFormulaColumn_Number(string formula, double expected) =>
        Recalc(formula).Should().Be(new NumberValue(expected));

    [Theory]
    [InlineData("ISTEXT(H1:J1)", true)]
    [InlineData("ISBLANK(H1:J1)", false)]
    [InlineData("ISERROR(H2:J2)", false)]
    [InlineData("EXACT(H1:J1,\"Ccc\")", true)]
    public void ValueParameter_IntersectsTheFormulaColumn_Logical(string formula, bool expected) =>
        Recalc(formula).Should().Be(new BoolValue(expected));

    [Fact]
    public void Concatenate_IntersectsEachArgument() =>
        Recalc("CONCATENATE(H1:J1,\"x\")").Should().Be(new TextValue("Cccx"));

    [Theory]
    [InlineData("ROW(A5:A9)", 5d)]
    [InlineData("COLUMN(C30:E30)", 3d)]
    [InlineData("COLUMN(H2:J2)", 8d)]
    [InlineData("ROW(H2:J2)", 2d)]
    public void ReferenceFunctionArrayResult_ShowsFirstElement(string formula, double expected) =>
        Recalc(formula).Should().Be(new NumberValue(expected));

    [Fact]
    public void OffAxisValueArgument_IsValueError() =>
        Recalc("LEN(H1:J1)", row: 10, col: 2).Should().Be(ErrorValue.Value);

    [Fact]
    public void ArrayParameter_KeepsTheWholeArray() =>
        Recalc("SUMPRODUCT(ABS(H2:J2))").Should().Be(new NumberValue(12.75));

    [Fact]
    public void ReferenceParameterExpression_IsIntersected() =>
        // Non-CSE SUM(H2:J2*2) in Excel 2019 and earlier intersects the operand: 9*2.
        Recalc("SUM(H2:J2*2)").Should().Be(new NumberValue(18));

    [Fact]
    public void IfReturningAReference_IsIntersectedPositionally() =>
        Recalc("IF(TRUE,H2:J2,0)").Should().Be(new NumberValue(9));

    [Fact]
    public void DynamicFormula_IsUnchanged() =>
        Recalc("LEN(H1:J1)", mode: FormulaArrayMode.Dynamic).Should().Be(new NumberValue(1));
}
