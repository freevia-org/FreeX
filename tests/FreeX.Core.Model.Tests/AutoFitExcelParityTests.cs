using FluentAssertions;
using FreeX.Core.Commands;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// AutoFit sizes recorded from real Excel (column widths in character units, row heights in
/// points) for the same inputs; FreeX must land within a small tolerance of each.
/// </summary>
public sealed class AutoFitExcelParityTests
{
    private const double PixelsPerPoint = 96.0 / 72.0;

    private static double Width(string text, string font = "Aptos Narrow", double size = 11, bool bold = false, int indent = 0, bool numeric = false) =>
        AutoFitSizingService.EstimateColumnWidth(
            [new AutoFitCellText(text, FontSize: size) { FontName = font, Bold = bold, IndentLevel = indent, IsNumeric = numeric }],
            defaultWidth: 8.43);

    private static double HeightPoints(string text, string font = "Aptos Narrow", double size = 11, bool wrap = false, double columnWidth = 8.43, bool numeric = false, int rotation = 0) =>
        AutoFitSizingService.EstimateRowHeight(
            [new AutoFitCellText(text, WrapText: wrap, ColumnWidth: columnWidth, TextRotation: rotation, FontSize: size) { FontName = font, IsNumeric = numeric }],
            defaultHeight: 14.5 * PixelsPerPoint) / PixelsPerPoint;

    [Theory]
    [InlineData("a", 1.36)]
    [InlineData("abcdefghij", 9.18)]
    [InlineData("WWWWWWWWWW", 16.91)]
    [InlineData("iiiiiiiiii", 5.73)]
    [InlineData("Hello World", 10.09)]
    [InlineData("Hello World, long text here 12345", 28.0)]
    [InlineData("A much longer cell text", 19.27)]
    public void ColumnWidth_AptosNarrow_MatchesExcel(string text, double excel) =>
        Width(text).Should().BeApproximately(excel, 0.6);

    [Fact]
    public void ColumnWidth_ShrinksBelowTheDefaultWidthLikeExcel() =>
        Width("abc").Should().BeLessThan(8.43).And.BeApproximately(3.45, 0.3);

    [Theory]
    [InlineData("Calibri", 18.55)]
    [InlineData("Arial", 21.18)]
    public void ColumnWidth_OtherFonts_MatchExcel(string font, double excel) =>
        Width("WWWWWWWWWW", font).Should().BeApproximately(excel, 0.4);

    [Fact]
    public void ColumnWidth_BoldIndentAndSize_MatchExcel()
    {
        Width("Hello World", bold: true).Should().BeApproximately(10.55, 0.3);
        Width("Hello World", indent: 1).Should().BeApproximately(11.91, 0.3);
        Width("Hello World", indent: 3).Should().BeApproximately(15.18, 0.4);
        Width("Hello World", size: 22).Should().BeApproximately(19.82, 0.8);
    }

    [Theory]
    [InlineData("1,234,567.89", 10.82)]
    [InlineData("2025-12-09", 9.45)]
    [InlineData("Tuesday, December 9, 2025", 23.18 + 0.0)]
    public void ColumnWidth_FormattedNumbersAndDates_MatchExcel(string display, double excel) =>
        Width(display, numeric: true).Should().BeApproximately(excel, 0.8);

    [Theory]
    [InlineData("Calibri", 14, 18.5)]
    [InlineData("Calibri", 24, 31)]
    [InlineData("Calibri", 48, 61.5)]
    [InlineData("Calibri", 72, 92)]
    [InlineData("Aptos Narrow", 24, 31)]
    [InlineData("Aptos Narrow", 72, 93.5)]
    [InlineData("Arial", 24, 29.5)]
    [InlineData("Arial", 72, 90.5)]
    [InlineData("Segoe UI", 24, 35)]
    public void RowHeight_SingleLine_MatchesExcelPointHeight(string font, double size, double excelPoints) =>
        HeightPoints("Xg", font, size).Should().BeApproximately(excelPoints, 1.2);

    [Fact]
    public void RowHeight_SmallFontsKeepTheDefaultRowHeight() =>
        HeightPoints("Xg", "Calibri", 8).Should().BeApproximately(14.5, 0.01);

    [Fact]
    public void RowHeight_WrappedText_CountsVisualLinesLikeExcel()
    {
        HeightPoints("abcdefghij klmnop qrstuv wxyz", wrap: true, columnWidth: 10).Should().BeApproximately(43.5, 0.6);
        HeightPoints("WWWWWWWWWWWW", wrap: true, columnWidth: 10).Should().BeApproximately(29, 0.6);
        HeightPoints("abcdefghijklmnopqrstuvwxyzabcdefghij", wrap: true, columnWidth: 10).Should().BeApproximately(58, 0.6);
        HeightPoints("a\nb\nc\nd", wrap: true, columnWidth: 10).Should().BeApproximately(58, 0.6);
    }

    [Fact]
    public void RowHeight_LineBreaksWithoutWrapTextStayOneLine() =>
        HeightPoints("a\nb\nc", wrap: false).Should().BeApproximately(14.5, 0.01);

    [Fact]
    public void RowHeight_NumericCellsNeverWrap() =>
        HeightPoints("123456789012", wrap: true, columnWidth: 10, numeric: true).Should().BeApproximately(14.5, 0.01);

    [Fact]
    public void RowHeight_RotatedText_MatchesExcel()
    {
        HeightPoints("Hello World", rotation: 90).Should().BeApproximately(55.5, 4);
        HeightPoints("Hello World", rotation: 45).Should().BeApproximately(49, 4);
    }

    [Fact]
    public void ColumnWidth_RotatedText_MatchesExcel()
    {
        AutoFitSizingService.EstimateColumnWidth([new AutoFitCellText("Hello World", TextRotation: 90) { FontName = "Aptos Narrow" }], 8.43)
            .Should().BeApproximately(4.09, 0.5);
        AutoFitSizingService.EstimateColumnWidth([new AutoFitCellText("Hello World", TextRotation: 45) { FontName = "Aptos Narrow" }], 8.43)
            .Should().BeApproximately(9.0, 0.8);
    }
}
