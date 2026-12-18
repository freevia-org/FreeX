using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartSeriesDisplayOrderTests
{
    [Theory]
    [InlineData(ChartType.StackedColumn)]
    [InlineData(ChartType.PercentStackedColumn)]
    [InlineData(ChartType.StackedArea)]
    [InlineData(ChartType.PercentStackedArea)]
    [InlineData(ChartType.StackedBar)]
    public void StacksAndLegend_UseSavedOrderWhileKeepingSeriesIds(ChartType type)
    {
        var chart = Chart(type, c =>
        {
            c.SeriesOrderOverrides = [new ChartSeriesOrderOverride(0, 1), new ChartSeriesOrderOverride(1, 0)];
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Bottom;
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"],
            [Series(0, "North", 10, 20), Series(1, "South", 30, 40)]));

        layout.Series.Select(series => series.SeriesIndex).Should().Equal(1, 0);
        layout.Legend.Entries.Select(entry => entry.Label).Should().Equal("South", "North");
        if (type is ChartType.StackedArea or ChartType.PercentStackedArea)
            layout.Series[1].BaselinePoints[0].Position.Should().Be(layout.Series[0].Points[0].Position);
    }

    [Fact]
    public void ClusteredColumns_UseSavedOrderForSlots()
    {
        var chart = Chart(ChartType.Column, c =>
            c.SeriesOrderOverrides = [new ChartSeriesOrderOverride(0, 1), new ChartSeriesOrderOverride(1, 0)]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A"],
            [Series(0, "North", 10), Series(1, "South", 20)]));

        layout.Series.Select(series => series.SeriesIndex).Should().Equal(1, 0);
        layout.Series[0].Bars[0].Rect.Left.Should().BeLessThan(layout.Series[1].Bars[0].Rect.Left);
    }

    [Fact]
    public void ComboArea_RespectsSavedLegendOrderAndAreaLayering()
    {
        var chart = Chart(ChartType.Column, c =>
        {
            c.ComboAreaSeriesIndexes = [1];
            c.SeriesPlotOrder = [1, 0];
            c.SeriesOrderOverrides = [new ChartSeriesOrderOverride(0, 0), new ChartSeriesOrderOverride(1, 1)];
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Bottom;
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"],
            [Series(0, "North", 10, 20), Series(1, "South", 20, 30)]));
        layout.Series.Select(series => series.SeriesIndex).Should().Equal(1, 0);
        layout.Legend.Entries.Select(entry => entry.Label).Should().Equal("North", "South");
    }

    [Fact]
    public void MissingOverrides_PreserveExistingOrder()
    {
        var chart = Chart(ChartType.StackedColumn);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A"],
            [Series(0, "North", 10), Series(1, "South", 20)]));
        layout.Series.Select(series => series.SeriesIndex).Should().Equal(0, 1);
    }
}
