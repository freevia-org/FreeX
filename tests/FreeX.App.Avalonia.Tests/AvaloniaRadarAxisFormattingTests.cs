using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaRadarAxisFormattingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task RadarLabelsRespectAxisFormattingAndVisibility()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Radar, ShowLegend = false,
                XAxisLabelTextColor = new CellColor(180, 20, 40), XAxisLabelFontSize = 16,
                YAxisLabelTextColor = new CellColor(20, 70, 180), YAxisLabelFontSize = 14,
                YAxisNumberFormatCode = "0.00"
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["North", "East", "South"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20, 15] }],
                PlotArea = new PlotRect(28, 28, 344, 244), TextMeasurer = new AvaloniaTextMeasurer(),
                ChartWidth = 400, ChartHeight = 300
            });
            var renderer = new AvaloniaChartRenderer(chart, WorkbookTheme.Office);
            var canvas = renderer.Render(layout, 400, 300);
            var labels = canvas.Children.OfType<TextBlock>().ToArray();
            var north = labels.Single(t => t.Text == "North");
            north.FontSize.Should().Be(16);
            ((ISolidColorBrush)north.Foreground!).Color.Should().Be(Color.FromRgb(180, 20, 40));
            var zero = labels.Single(t => t.Text == "0.00");
            zero.FontSize.Should().Be(14);
            ((ISolidColorBrush)zero.Foreground!).Color.Should().Be(Color.FromRgb(20, 70, 180));

            chart.ShowXAxisLabels = false;
            chart.ShowYAxisLabels = false;
            renderer.Render(layout, 400, 300).Children.OfType<TextBlock>().Should().BeEmpty();
        }, CancellationToken.None);
    }
}
