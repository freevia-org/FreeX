using FluentAssertions;
using FreeX.Core.Commands;

namespace FreeX.Core.Model.Tests;

/// <summary>Excel word-wraps a cell's text at spaces, measuring it in the cell's font.</summary>
public sealed class WrapTextAutoFitLineCountTests
{
    [Fact]
    public void LongSentence_InDefaultColumn_WrapsOntoNineLines_AsInExcel()
    {
        // Measured in Excel: Calibri 11 in an 8.43-wide column auto-fits this row to 130.5pt (9 lines).
        AutoFitSizingService.CountWordWrappedLines(
            "A fairly long note that should wrap onto several lines in the cell", 8.43, 11).Should().Be(9);
    }

    [Fact]
    public void WrappedRow_AutoFitsToExcelsHeight()
    {
        var height = AutoFitSizingService.EstimateRowHeight(
            [new AutoFitCellText("A fairly long note that should wrap onto several lines in the cell", WrapText: true,
                ColumnWidth: 8.43, FontSize: 11, FontName: "Calibri")],
            20);
        (height * 72.0 / 96.0).Should().BeApproximately(130.5, 0.01);
    }

    [Fact]
    public void WordWiderThanTheCell_BreaksBetweenCharacters()
    {
        AutoFitSizingService.CountWordWrappedLines(new string('W', 30), 8.43, 11).Should().BeGreaterThan(3);
        AutoFitSizingService.CountWordWrappedLines("short", 8.43, 11).Should().Be(1);
    }
}
