using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartDataTableAxisClassificationTests
{
    [Theory]
    [InlineData(ChartType.Column, true)]
    [InlineData(ChartType.Line, true)]
    [InlineData(ChartType.ThreeDArea, true)]
    [InlineData(ChartType.Bar, false)]
    [InlineData(ChartType.Radar, false)]
    [InlineData(ChartType.Pie, false)]
    [InlineData(ChartType.Histogram, false)]
    [InlineData(ChartType.Surface, false)]
    public void HeaderReplacesLabelsOnlyOnHorizontalCategoryAxes(ChartType type, bool replacesLabels)
    {
        var chart = new ChartModel { Type = type, DataTable = new ChartDataTableModel(), ShowXAxisLabels = true };
        ChartDataTableRowsPlanner.AlignsToCategoryAxis(chart).Should().Be(replacesLabels);
        ChartDataTableLayoutPlanner.HideCategoryLabelsUnderTable(chart).ShowXAxisLabels.Should().Be(!replacesLabels);
        chart.ShowXAxisLabels.Should().BeTrue();
    }
}
