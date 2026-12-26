using System.Globalization;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class InsertChartBubbleSizeTests
{
    [Fact]
    public void BubbleSizesRoundTripAndCanBeEditedPerSeries()
    {
        var culture = CultureInfo.GetCultureInfo("fr-FR");
        var seed = Chart.Create(ChartKind.Bubble, ["A", "B"], [2, 3], "First", "Bubbles");
        seed.Series[0].BubbleSizes.AddRange([4.5, 6]);
        var second = new ChartSeries("Second", [8, 9]);
        second.BubbleSizes.AddRange([10, 11]);
        seed.Series.Add(second);

        var state = InsertChartDialogPlanner.BuildInitialState(seed, culture);
        state.Rows[0].BubbleSizes.Should().Equal("4,5", "10");
        state.Rows[1].BubbleSizes.Should().Equal("6", "11");

        InsertChartDialogPlanner.TryBuildResult(
            ChartKind.Bubble, ChartGrouping.Standard, state.Title, state.SeriesNames,
            [
                new InsertChartDialogRow("A", ["2", "8"]) { BubbleSizes = ["7,25", "0"] },
                new InsertChartDialogRow("B", ["3", "9"]) { BubbleSizes = ["", "12"] }
            ], culture, null, seed, out var result, out var error).Should().BeTrue();

        error.Should().BeNull();
        result!.Series[0].BubbleSizes.Should().Equal(7.25, 3);
        result.Series[1].BubbleSizes.Should().Equal(0, 12);
        seed.Series[0].BubbleSizes.Should().Equal(4.5, 6);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e16")]
    [InlineData("invalid")]
    public void BubbleSizesRejectInvalidValues(string size)
    {
        InsertChartDialogPlanner.TryBuildResult(
            ChartKind.Bubble, ChartGrouping.Standard, "Chart", ["Series"],
            [new InsertChartDialogRow("A", ["2"]) { BubbleSizes = [size] }],
            CultureInfo.InvariantCulture, null, null, out var result, out var error).Should().BeFalse();
        result.Should().BeNull();
        error.Should().Be(InsertChartDialogPlanner.InvalidBubbleSizeMessage);
    }

    [Fact]
    public void NonBubbleChartsIgnoreHiddenSizeInputs()
    {
        InsertChartDialogPlanner.TryBuildResult(
            ChartKind.Line, ChartGrouping.Standard, "Chart", ["Series"],
            [new InsertChartDialogRow("A", ["2"]) { BubbleSizes = ["invalid"] }],
            CultureInfo.InvariantCulture, null, null, out var result, out var error).Should().BeTrue();
        error.Should().BeNull();
        result!.Series[0].BubbleSizes.Should().BeEmpty();
    }
}
