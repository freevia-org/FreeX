using FluentAssertions;
using FreeX.Core.Commands;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Row AutoFit for rotated text, checked against Excel 365 (Calibri 11). Heights are in pixels
/// (4/3 px per point). The E2E harness found FreeX 1-2 pt short for vertical and rotated-up headers.
/// </summary>
public sealed class AutoFitRotatedRowHeightExcelParityTests
{
    private static double HeightPoints(string text, int rotation) =>
        AutoFitSizingService.EstimateRowHeight([new AutoFitCellText(text, TextRotation: rotation, FontSize: 11, FontName: "Calibri")], 19.33) * 0.75;

    [Theory]
    [InlineData("Qty", 44.5)]
    [InlineData("Item", 59.0)]
    [InlineData("Price", 73.5)]
    public void StackedText_MatchesExcel(string text, double excelPoints) =>
        HeightPoints(text, 255).Should().BeApproximately(excelPoints, 0.3);

    [Theory]
    [InlineData("Item", 24.5)]
    [InlineData("Quantity", 42.5)]
    [InlineData("A longer header text", 92.5)]
    public void RotatedUp_IsWithinOnePointOfExcel(string text, double excelPoints) =>
        HeightPoints(text, 90).Should().BeApproximately(excelPoints, 1.0);

    [Theory]
    [InlineData("Item", 27.0)]
    [InlineData("Quantity", 39.5)]
    [InlineData("A longer header text", 74.5)]
    public void Angled45_IsWithinOnePointOfExcel(string text, double excelPoints) =>
        HeightPoints(text, 45).Should().BeApproximately(excelPoints, 1.0);
}
