using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Calc.Tests;

public sealed class CellInfoAddressOnlyDependencyTests
{
    [Fact]
    public void CellWidthOfOwnColumn_IsNotCircular()
    {
        // Excel-saved POI 47804.xlsx: =CELL("width",A:A) in A2 shows the column width, not a
        // circular-reference result.
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ColumnWidths[2] = 12;
        var a2 = new CellAddress(sheet.Id, 2, 1);
        var b2 = new CellAddress(sheet.Id, 2, 2);
        var c2 = new CellAddress(sheet.Id, 2, 3);
        sheet.SetFormula(a2, "INDEX(CELL(\"width\",A:A),1,1)");
        sheet.SetFormula(b2, "INDEX(CELL(\"width\",B:B),1,1)");
        sheet.SetFormula(c2, "CELL(\"col\",C1:C9)");

        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

        sheet.GetValue(a2).Should().Be(new NumberValue(8));
        sheet.GetValue(b2).Should().Be(new NumberValue(12));
        sheet.GetValue(c2).Should().Be(new NumberValue(3));
    }
}
