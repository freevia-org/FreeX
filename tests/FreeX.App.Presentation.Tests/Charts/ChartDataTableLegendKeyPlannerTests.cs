using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartDataTableLegendKeyPlannerTests
{
    [Fact]
    public void KeysUseActualSeriesIndexesAndPreserveUnmarkedLabels()
    {
        var chart = new ChartModel { Type = ChartType.Column, DataTable = new ChartDataTableModel { ShowLegendKeys = true } };
        var request = Request(chart,
            new ChartSeriesData { SeriesIndex = 4, Values = [1] },
            new ChartSeriesData { SeriesIndex = 7, Values = [2] });
        // Series-by-category table: keys sit before each series name, indexed by row.
        var keys = ChartDataTableLegendKeyPlanner.GetKeys(chart, request, [["", "A"], ["* Sales", "1"], ["* Costs", "2"]]);
        keys.Should().BeEquivalentTo(new Dictionary<int, int> { [1] = 4, [2] = 7 });
        ChartDataTableLegendKeyPlanner.TryGetKey(true, keys, 2, 0, out var series).Should().BeTrue();
        series.Should().Be(7);
        ChartDataTableLegendKeyPlanner.TryGetKey(true, keys, 0, 1, out _).Should().BeFalse("the header row holds categories");
        ChartDataTableLegendKeyPlanner.GetLabel("* Sales", true).Should().Be("Sales");
        ChartDataTableLegendKeyPlanner.GetLabel("* Sales", false).Should().Be("* Sales");
        chart.DataTable.ShowLegendKeys = false;
        ChartDataTableLegendKeyPlanner.GetKeys(chart, request, [["", "A"], ["* Sales", "1"]]).Should().BeEmpty();
    }

    [Fact]
    public void StockKeysDistinguishVolumeFromPrices()
    {
        var chart = new ChartModel { Type = ChartType.Stock, DataTable = new ChartDataTableModel { ShowLegendKeys = true } };
        var request = Request(chart, new ChartSeriesData { SeriesIndex = 0, Values = [1], VolumeValues = [10] });
        var keys = ChartDataTableLegendKeyPlanner.GetKeys(chart, request, [["", "* Volume", "* High", "* Close"]]);
        keys.Should().BeEquivalentTo(new Dictionary<int, int>
        {
            [1] = ChartDataTableLegendKeyPlanner.StockVolume,
            [2] = ChartDataTableLegendKeyPlanner.StockPrice,
            [3] = ChartDataTableLegendKeyPlanner.StockPrice,
        });
    }

    private static ChartLayoutRequest Request(ChartModel chart, params ChartSeriesData[] series) => new()
    {
        Chart = chart,
        Categories = ["A"],
        Series = series,
        PlotArea = new PlotRect(0, 0, 400, 300),
        TextMeasurer = new FixedTextMeasurer(),
    };

    private sealed class FixedTextMeasurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontName, double fontSize, bool bold, bool italic) =>
            new((text?.Length ?? 0) * fontSize * 0.6, fontSize + 4);
    }
}
