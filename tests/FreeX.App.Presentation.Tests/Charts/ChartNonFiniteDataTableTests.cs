using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartNonFiniteDataTableTests
{
    [Fact]
    public void BubbleTableOmitsNonFiniteCoordinatesAndSizesEvenWithDisplayText()
    {
        var chart = new ChartModel { Type = ChartType.Bubble };
        ChartSeriesData[] series =
        [
            new() { SeriesIndex = 0, Values = [double.NaN, 4], XValues = [double.PositiveInfinity, 2],
                XDisplayValues = ["infinite", "2"], DisplayValues = ["NaN", "4"],
                SizeValues = [double.NegativeInfinity, 6], SizeDisplayValues = ["infinite", "6"] }
        ];
        var rows = ChartXYDataTablePlanner.Build(chart, series);
        Assert.Equal(new[] { "", "", "" }, rows[1]);
        Assert.Equal(new[] { "2", "4", "6" }, rows[2]);
    }

    [Fact]
    public void StockTableOmitsNonFinitePricesAndVolumeEvenWithDisplayText()
    {
        var chart = new ChartModel { Type = ChartType.Stock };
        var series = new ChartSeriesData { SeriesIndex = 0, Values = [double.NaN], DisplayValues = ["NaN"],
            HighValues = [double.PositiveInfinity], LowValues = [1],
            VolumeValues = [double.NegativeInfinity], VolumeDisplayValues = ["infinite"] };
        var rows = ChartStockDataTablePlanner.Build(chart, series, ["Day"]);
        Assert.Equal(new[] { "Day", "", "", "1", "" }, rows[1]);
    }
}
