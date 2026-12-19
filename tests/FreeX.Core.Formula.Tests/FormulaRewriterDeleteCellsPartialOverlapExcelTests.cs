using FreeX.Core.Formula;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// Delete Cells references that only partly overlap the shifted band, checked against Excel 365
/// (Range.Delete through COM). Excel leaves such a range alone unless it lies inside the deleted
/// cells' other axis, where it loses the deleted run at its start or end.
/// </summary>
public class FormulaRewriterDeleteCellsPartialOverlapExcelTests
{
    // Delete B2:B3, shift cells left.
    [Theory]
    [InlineData("SUM(B2:B4)", "SUM(B4:B4)")]
    [InlineData("SUM(B1:B3)", "SUM(B1:B1)")]
    [InlineData("SUM(B1:B4)", null)]
    [InlineData("SUM(D2:D4)", null)]
    [InlineData("SUM(A2:C4)", null)]
    [InlineData("SUM(A1:D4)", null)]
    [InlineData("SUM(C2:C4)", null)]
    [InlineData("SUM(B2:C4)", null)]
    [InlineData("SUM(C1:D3)", null)]
    [InlineData("SUM(B2:D3)", "SUM(B2:C3)")]
    [InlineData("D2", "C2")]
    public void ShiftLeft_MatchesExcel(string formula, string? expected)
    {
        var op = new DeleteCellsShiftLeftOp("Sheet1", BandStartRow: 2, BandEndRow: 3,
            DeletedStartCol: 2, DeletedEndCol: 2, BandEndCol: 16384, Count: 1);
        FormulaRewriter.Rewrite(formula, op, "Sheet1").Should().Be(expected);
    }

    // Delete B2:C2, shift cells up.
    [Theory]
    [InlineData("SUM(B2:D2)", "SUM(D2:D2)")]
    [InlineData("SUM(A2:B4)", null)]
    [InlineData("SUM(A2:D2)", null)]
    [InlineData("SUM(B1:D1)", null)]
    [InlineData("SUM(D1:D4)", null)]
    [InlineData("SUM(B1:C4)", "SUM(B1:C3)")]
    [InlineData("SUM(B1:B4)", "SUM(B1:B3)")]
    [InlineData("SUM(B3:C5)", "SUM(B2:C4)")]
    public void ShiftUp_MatchesExcel(string formula, string? expected)
    {
        var op = new DeleteCellsShiftUpOp("Sheet1", DeletedStartRow: 2, DeletedEndRow: 2,
            BandEndRow: 1048576, RangeStartCol: 2, RangeEndCol: 3, Count: 1);
        FormulaRewriter.Rewrite(formula, op, "Sheet1").Should().Be(expected);
    }
}
