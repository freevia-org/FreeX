using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class ChartLabelSeparatorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" | ")]
    [InlineData("\n")]
    public void OptionsPreserveAuthoredSeparatorsWhenCommittingUnchanged(string? separator)
    {
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered };
        chart.DataLabels = new ChartDataLabels { ShowValue = true, Separator = separator };
        var series = new ChartSeries
        {
            DataLabels = new ChartDataLabels { ShowValue = true, Separator = separator }
        };
        series.Values.Add(10);
        series.PointStyles[0] = new ChartPointStyle
        {
            DataLabels = new ChartDataLabels { ShowValue = true, Separator = separator }
        };
        chart.Series.Add(series);

        var display = ChartDisplayOptionsPlanner.FromChart(chart);
        display.SetLabelSeparator(display.LabelSeparator);
        display.BuildCommitPlan().LabelSeparator.Should().Be(separator);

        var seriesPlanner = ChartSeriesOptionsPlanner.FromChart(chart);
        seriesPlanner.SetLabelSeparator(seriesPlanner.LabelSeparator);
        seriesPlanner.BuildCommitPlan().DataLabels!.Separator.Should().Be(separator);

        var point = ChartPointOptionsPlanner.FromChart(chart);
        point.SetLabelSeparator(point.LabelSeparator);
        point.BuildCommitPlan().DataLabels!.Separator.Should().Be(separator);
    }

    [Fact]
    public void ClearingAnAuthoredSeparatorProducesAnExplicitEmptySeparator()
    {
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered };
        chart.DataLabels = new ChartDataLabels { Separator = " | " };
        var planner = ChartDisplayOptionsPlanner.FromChart(chart);
        planner.SetLabelSeparator("");
        planner.BuildCommitPlan().LabelSeparator.Should().Be("");
    }
}
