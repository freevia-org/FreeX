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
    [Fact]
    public async Task RadarLabelsRespectAxisRotation()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Radar, ShowLegend = false,
                XAxisLabelAngle = 45, YAxisLabelAngle = -30, YAxisNumberFormatCode = "0.00"
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["North", "East", "South"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20, 15] }],
                PlotArea = new PlotRect(28, 28, 344, 244), TextMeasurer = new AvaloniaTextMeasurer(),
                ChartWidth = 400, ChartHeight = 300
            });
            var labels = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(layout, 400, 300).Children.OfType<TextBlock>().ToArray();
            var north = labels.Single(t => t.Text == "North");
            north.RenderTransform.Should().BeOfType<RotateTransform>().Which.Angle.Should().Be(45);
            north.RenderTransformOrigin.Should().Be(global::Avalonia.RelativePoint.Center);
            var zero = labels.Single(t => t.Text == "0.00");
            zero.RenderTransform.Should().BeOfType<RotateTransform>().Which.Angle.Should().Be(-30);
            zero.RenderTransformOrigin.Should().Be(global::Avalonia.RelativePoint.Center);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LongRadarCategoryLabelsStayInsidePlot()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Radar, ShowLegend = false };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["North", new string('W', 60), "South", "West category"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20, 15, 12] }],
                PlotArea = new PlotRect(28, 28, 344, 244), TextMeasurer = new AvaloniaTextMeasurer(),
                ChartWidth = 400, ChartHeight = 300
            });
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 400, 300);
            var label = canvas.Children.OfType<TextBlock>().Single(t => t.Text == new string('W', 60));
            label.Measure(global::Avalonia.Size.Infinity);
            var bounds = layout.Radar!.PlotBounds;
            Canvas.GetLeft(label).Should().BeGreaterThanOrEqualTo(bounds.Left);
            (Canvas.GetLeft(label) + label.DesiredSize.Width).Should().BeLessThanOrEqualTo(bounds.Right + 0.01);
            Canvas.GetTop(label).Should().BeGreaterThanOrEqualTo(bounds.Top);
            (Canvas.GetTop(label) + label.DesiredSize.Height).Should().BeLessThanOrEqualTo(bounds.Bottom + 0.01);
            layout.Radar.OuterRadius.Should().BeGreaterThan(0);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LongRadarValueLabelsStayInsidePlot()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Radar, ShowLegend = false, ShowXAxisLabels = false,
                YAxisNumberFormatCode = "\"Revenue in United States dollars per reporting period \"0"
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["North", "East", "South"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20, 15] }],
                PlotArea = new PlotRect(28, 28, 344, 244), TextMeasurer = new AvaloniaTextMeasurer(),
                ChartWidth = 400, ChartHeight = 300
            });
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 400, 300);
            var labels = canvas.Children.OfType<TextBlock>().ToArray();
            labels.Should().Contain(label => label.Text != null && label.Text.Contains("Revenue"));
            foreach (var label in labels)
            {
                label.Measure(global::Avalonia.Size.Infinity);
                Canvas.GetLeft(label).Should().BeGreaterThanOrEqualTo(layout.Radar!.PlotBounds.Left);
                (Canvas.GetLeft(label) + label.DesiredSize.Width).Should().BeLessThanOrEqualTo(layout.Radar.Center.X);
                Canvas.GetTop(label).Should().BeGreaterThanOrEqualTo(layout.Radar.PlotBounds.Top);
                (Canvas.GetTop(label) + label.DesiredSize.Height).Should().BeLessThanOrEqualTo(layout.Radar.PlotBounds.Bottom);
            }
        }, CancellationToken.None);
    }

}
