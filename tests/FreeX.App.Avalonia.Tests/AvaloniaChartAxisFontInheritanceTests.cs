using Avalonia.Controls;
using Avalonia.Headless;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartAxisFontInheritanceTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public void EditingAnotherAxisSettingDoesNotAuthorAnInheritedFontSize()
    {
        var chart = new ChartModel { ChartDefaultFontSize = 18 };
        var original = ChartAxisPlanner.Read(chart, useXAxis: true);
        var unchangedSize = ChartAxisPlanner.PlanEdit(original, original with { LabelAngle = 45 });
        Assert.Null(unchangedSize.XAxisLabelFontSize);
        var changedSize = ChartAxisPlanner.PlanEdit(original, original with { LabelFontSize = 22 });
        Assert.Equal(22, changedSize.XAxisLabelFontSize);
    }

    [Fact]
    public async Task RenderedAxisLabelsFollowChartDefaultUntilExplicitlyOverridden()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false,
                ChartDefaultFontSize = 18, YAxisLabelFontSize = 11
            };

            void Check(double xSize, double ySize)
            {
                var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
                {
                    Chart = chart, Categories = ["North", "South"],
                    Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] }],
                    PlotArea = new PlotRect(40, 35, 240, 150), TextMeasurer = new AvaloniaTextMeasurer(),
                    ChartWidth = 340, ChartHeight = 250
                });
                var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 340, 250);
                var labels = canvas.Children.OfType<TextBlock>().ToArray();
                Assert.Equal(xSize, labels.Single(label => label.Text == "North").FontSize);
                var valueLabel = layout.ValueAxis!.Ticks.First(tick => tick.Label.Length > 0).Label;
                Assert.Equal(ySize, labels.Single(label => label.Text == valueLabel).FontSize);
            }

            Check(18, 11);
            chart.ChartDefaultFontSize = 24;
            Check(24, 11);
            chart.XAxisLabelFontSize = 24;
            chart.ChartDefaultFontSize = 30;
            Check(24, 11);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SecondaryLabelsInheritTheChartDefaultIndependentlyOfThePrimaryAxis()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false, ShowSecondaryAxis = true,
                SecondaryAxisSeriesIndexes = [1], ChartDefaultFontSize = 24, YAxisLabelFontSize = 17
            };

            void Check(double expected)
            {
                var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
                {
                    Chart = chart, Categories = ["North", "South"],
                    Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2] },
                        new ChartSeriesData { SeriesIndex = 1, Values = [1000, 2000] }],
                    PlotArea = new PlotRect(40, 35, 240, 150), TextMeasurer = new AvaloniaTextMeasurer(),
                    ChartWidth = 340, ChartHeight = 250
                });
                var primary = layout.ValueAxis!.Ticks.Select(tick => tick.Label).ToHashSet();
                var secondaryLabel = layout.SecondaryValueAxis!.Ticks.First(tick =>
                    tick.Label.Length > 0 && !primary.Contains(tick.Label)).Label;
                var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 340, 250);
                Assert.Equal(expected, canvas.Children.OfType<TextBlock>().Single(label => label.Text == secondaryLabel).FontSize);
            }

            Check(24);
            chart.ChartDefaultFontSize = 30;
            Check(30);
            chart.SecondaryAxisLabelFontSize = 17;
            chart.ChartDefaultFontSize = 22;
            Check(17);
        }, CancellationToken.None);
    }
}
