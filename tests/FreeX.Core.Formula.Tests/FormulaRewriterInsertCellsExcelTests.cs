using FreeX.Core.Formula;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

/// <summary>Insert Cells reference adjustment, checked against Excel 365 (Range.Insert through COM).</summary>
public class FormulaRewriterInsertCellsExcelTests
{
    // Insert at B2:B3, shift cells right.
    [Theory]
    [InlineData("SUM(B2:B4)", null)]
    [InlineData("SUM(B1:B3)", null)]
    [InlineData("SUM(B1:B4)", null)]
    [InlineData("SUM(D2:D4)", null)]
    [InlineData("SUM(A2:C4)", null)]
    [InlineData("SUM(A1:D4)", null)]
    [InlineData("SUM(A2:A3)", null)]
    [InlineData("B2", "C2")]
    [InlineData("D2", "E2")]
    [InlineData("SUM(B2:D3)", "SUM(C2:E3)")]
    [InlineData("SUM(A2:B3)", "SUM(A2:C3)")]
    [InlineData("SUM(C2:D3)", "SUM(D2:E3)")]
    [InlineData("SUM(B2:B3)", "SUM(C2:C3)")]
    public void ShiftRight_MatchesExcel(string formula, string? expected)
    {
        var op = new InsertCellsShiftRightOp("Sheet1", BandStartRow: 2, BandEndRow: 3,
            RangeStartCol: 2, BandEndCol: 16384, InsertBeforeCol: 2, Count: 1);
        FormulaRewriter.Rewrite(formula, op, "Sheet1").Should().Be(expected);
    }

    // Insert at B2:C2, shift cells down.
    [Theory]
    [InlineData("SUM(B1:D1)", null)]
    [InlineData("SUM(A2:B4)", null)]
    [InlineData("SUM(B2:D2)", null)]
    [InlineData("SUM(D1:D4)", null)]
    [InlineData("SUM(A2:D2)", null)]
    [InlineData("SUM(B1:C1)", null)]
    [InlineData("SUM(B1:C4)", "SUM(B1:C5)")]
    [InlineData("SUM(B1:B4)", "SUM(B1:B5)")]
    [InlineData("SUM(B3:C5)", "SUM(B4:C6)")]
    [InlineData("SUM(B2:C4)", "SUM(B3:C5)")]
    [InlineData("B2", "B3")]
    [InlineData("SUM(B2:B4)", "SUM(B3:B5)")]
    public void ShiftDown_MatchesExcel(string formula, string? expected)
    {
        var op = new InsertCellsShiftDownOp("Sheet1", BandStartRow: 2, BandEndRow: 1048576,
            RangeStartCol: 2, RangeEndCol: 3, InsertBeforeRow: 2, Count: 1);
        FormulaRewriter.Rewrite(formula, op, "Sheet1").Should().Be(expected);
    }
}
