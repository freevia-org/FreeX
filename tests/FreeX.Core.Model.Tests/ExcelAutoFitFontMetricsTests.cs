using FreeX.Core.Commands;
using FluentAssertions;

namespace FreeX.Core.Model.Tests;

public sealed class ExcelAutoFitFontMetricsTests
{
    // Excel 365 for Windows, measured with AutoFit in a new workbook.
    [Theory]
    [InlineData("Calibri", 11, 14.5)]
    [InlineData("Calibri", 24, 31)]
    [InlineData("Calibri", 48, 61.5)]
    [InlineData("Calibri", 72, 92)]
    [InlineData("Arial", 14, 17.5)]
    [InlineData("Arial", 24, 29.5)]
    [InlineData("Arial", 48, 60)]
    [InlineData("Aptos", 28, 37)]
    [InlineData("Aptos", 36, 47.5)]
    [InlineData("Aptos Narrow", 24, 31)]
    [InlineData("Calibri", 16.25, 21.5)]
    public void SingleLine_UsesMeasuredFontHeight(string font, double size, double expectedPoints)
    {
        var cell = new AutoFitCellText("Sample", FontSize: size, FontName: font);
        var pixels = AutoFitSizingService.EstimateRowHeight([cell], 20);
        (pixels * 72 / 96).Should().BeApproximately(expectedPoints, 0.001);
    }

    [Fact]
    public void MixedFonts_UsesTallestCellAndPreservesEmptySelectionDefault()
    {
        var cells = new[]
        {
            new AutoFitCellText("Calibri", FontSize: 24, FontName: "Calibri"),
            new AutoFitCellText("Aptos", FontSize: 24, FontName: "Aptos"),
            new AutoFitCellText("Arial", FontSize: 24, FontName: "Arial")
        };
        (AutoFitSizingService.EstimateRowHeight(cells, 20) * 72 / 96)
            .Should().BeApproximately(31, 0.001);
        AutoFitSizingService.EstimateRowHeight(Array.Empty<AutoFitCellText>(), 20).Should().Be(20);
    }

    [Fact]
    public void MultipleLines_UsesMeasuredFontHeightPerLine()
    {
        var cell = new AutoFitCellText("First\nSecond", FontSize: 24, FontName: "Calibri");
        (AutoFitSizingService.EstimateRowHeight([cell], 20) * 72 / 96)
            .Should().BeApproximately(62, 0.001);
    }

    [Theory]
    [InlineData("Calibri", 8, 2, 22)]
    [InlineData("Calibri", 8, 3, 32.5)]
    [InlineData("Arial", 11, 2, 28.5)]
    [InlineData("Arial", 11, 3, 42.5)]
    [InlineData("Aptos", 10, 3, 39.5)]
    public void SmallFonts_MultipleLinesUseExcelLinePitch(string font, double size, int lines, double expectedPoints)
    {
        var cell = new AutoFitCellText(string.Join("\n", Enumerable.Repeat("Sample", lines)), FontSize: size, FontName: font);
        (AutoFitSizingService.EstimateRowHeight([cell], 20) * 72 / 96)
            .Should().BeApproximately(expectedPoints, 0.001);
    }

    [Fact]
    public void UnknownFont_PreservesProportionalFallback()
    {
        var cell = new AutoFitCellText("First\nSecond", FontSize: 8, FontName: "Unmeasured");
        AutoFitSizingService.EstimateRowHeight([cell], 20)
            .Should().BeApproximately(8 * (14.5 * 96 / 72) / 11 * 2, 0.001);
    }
}
