using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartCategoryTableSlotsTests
{
    [Fact]
    public void CategoryTableIncludesTrailingCategorySlotsWithNoValues()
    {
        var chart = new ChartModel { Type = ChartType.Column };
        ChartSeriesData[] series =
        [
            new() { SeriesIndex = 0, Name = "North", Values = [12], DisplayValues = ["12", "stale"] },
            new() { SeriesIndex = 1, Name = "South", Values = [3, 4], DisplayValues = ["3", "4"] }
        ];

        var rows = ChartDataTableRowsPlanner.Build(chart, series, ["Jan", "Feb", "Mar"]);

        Assert.Equal(new[] { "", "Jan", "Feb", "Mar" }, rows[0]);
        Assert.Equal(new[] { "North", "12", "", "" }, rows[1]);
        Assert.Equal(new[] { "South", "3", "4", "" }, rows[2]);
    }

    [Fact]
    public void CategoryTableDoesNotIncludeValuesBeyondTheCategoryAxis()
    {
        var chart = new ChartModel { Type = ChartType.Line };
        ChartSeriesData[] series = [new() { SeriesIndex = 0, Name = "North", Values = [12, 34, 56] }];

        var rows = ChartDataTableRowsPlanner.Build(chart, series, ["Jan", "Feb"]);

        Assert.Equal(new[] { "", "Jan", "Feb" }, rows[0]);
        Assert.Equal(new[] { "North", "12", "34" }, rows[1]);
    }

    [Fact]
    public void CategoryTableWithoutCategoryLabelsStillUsesValueSlots()
    {
        var chart = new ChartModel { Type = ChartType.Column };
        ChartSeriesData[] series = [new() { SeriesIndex = 0, Name = "North", Values = [12, 34] }];

        var rows = ChartDataTableRowsPlanner.Build(chart, series, []);

        Assert.Equal(new[] { "", "", "" }, rows[0]);
        Assert.Equal(new[] { "North", "12", "34" }, rows[1]);
    }
}
