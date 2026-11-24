using System.Threading;
using System.Threading.Tasks;

using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;

using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaStockBorderFormattingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task Stock_candles_use_each_direction_border_color_and_thickness()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Stock,
                StockSubtype = StockChartSubtype.OpenHighLowClose,
                ShowLegend = false,
                UpBarBorderColor = new CellColor(220, 20, 60),
                UpBarBorderThickness = 2.25,
                DownBarBorderColor = new CellColor(30, 90, 220),
                DownBarBorderThickness = 3.5,
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["Up", "Down"],
                Series =
                [
                    new ChartSeriesData
                    {
                        SeriesIndex = 0,
                        Name = "Stock",
                        Values = [12, 8],
                        OpenValues = [10, 10],
                        HighValues = [14, 12],
                        LowValues = [9, 7],
                    }
                ],
                PlotArea = new PlotRect(0, 0, 300, 200),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };
            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
            var candles = canvas.Children.OfType<Rectangle>()
                .Where(rectangle => rectangle.StrokeThickness > 2)
                .ToArray();

            candles.Should().HaveCount(2);
            candles[0].StrokeThickness.Should().Be(2.25);
            ((ISolidColorBrush)candles[0].Stroke!).Color.Should().Be(new Color(255, 220, 20, 60));
            candles[1].StrokeThickness.Should().Be(3.5);
            ((ISolidColorBrush)candles[1].Stroke!).Color.Should().Be(new Color(255, 30, 90, 220));
        }, CancellationToken.None);
    }
}
