using FluentAssertions;

namespace FreeX.App.Services.Tests;

public sealed class FontSizePlannerTests
{
    [Theory]
    [InlineData(6, 7)]
    [InlineData(7, 8)]
    [InlineData(8, 9)]
    [InlineData(10, 11)]
    [InlineData(11, 12)]
    [InlineData(12, 14)]
    [InlineData(13, 14)]
    [InlineData(22, 24)]
    [InlineData(24, 26)]
    [InlineData(28, 36)]
    [InlineData(36, 48)]
    [InlineData(48, 72)]
    [InlineData(72, 80)]
    [InlineData(80, 90)]
    [InlineData(405, 409)]
    public void Increase_WalksExcelFontSizeList(double current, double expected)
    {
        FontSizePlanner.Increase(current).Should().Be(expected);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(8, 7)]
    [InlineData(9, 8)]
    [InlineData(11, 10)]
    [InlineData(12, 11)]
    [InlineData(13, 12)]
    [InlineData(14, 12)]
    [InlineData(26, 24)]
    [InlineData(28, 26)]
    [InlineData(36, 28)]
    [InlineData(72, 48)]
    [InlineData(80, 72)]
    [InlineData(90, 80)]
    public void Decrease_WalksExcelFontSizeListAndClampsAtOne(double current, double expected)
    {
        FontSizePlanner.Decrease(current).Should().Be(expected);
    }

    [Theory]
    [InlineData(8, 18)]
    [InlineData(11, 20)]
    [InlineData(16, 28)]
    [InlineData(24, 41)]
    [InlineData(48, 84)]
    public void EstimateFittingRowHeight_CoversFontAtMinimumExcelRowHeight(double fontSize, double expected)
    {
        FontSizePlanner.EstimateFittingRowHeight(fontSize).Should().Be(expected);
    }
}
