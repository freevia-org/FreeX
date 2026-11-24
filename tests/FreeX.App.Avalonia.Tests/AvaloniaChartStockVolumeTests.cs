using System.Threading;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;

using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartStockVolumeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task Volume_stock_chart_renders_the_shared_volume_column_geometry()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Stock,
                StockSubtype = StockChartSubtype.VolumeHighLowClose,
                ShowLegend = false,
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["D1", "D2"],
                Series =
                [
                    new ChartSeriesData
                    {
                        SeriesIndex = 0,
                        Name = "Stock",
                        Values = [12d, 15d],
                        HighValues = [14d, 18d],
                        LowValues = [10d, 13d],
                        VolumeValues = [100d, 250d],
                    }
                ],
                PlotArea = new PlotRect(0, 0, 300, 200),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };
            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
            var renderedBars = canvas.Children.OfType<Rectangle>().ToArray();

            layout.Series[0].StockVolumeBars.Should().HaveCount(2);
            foreach (var expected in layout.Series[0].StockVolumeBars)
            {
                renderedBars.Should().ContainSingle(rectangle =>
                    Math.Abs(Canvas.GetLeft(rectangle) - expected.Rect.X) < 1e-9 &&
                    Math.Abs(Canvas.GetTop(rectangle) - expected.Rect.Y) < 1e-9 &&
                    Math.Abs(rectangle.Width - expected.Rect.Width) < 1e-9 &&
                    Math.Abs(rectangle.Height - expected.Rect.Height) < 1e-9);
            }
        }, CancellationToken.None);
    }
}
