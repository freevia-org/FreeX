using System.Threading;
using Avalonia.Controls;
using Avalonia.Headless;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartTitleOverlayTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task OverlayTitleCanUseFullFontSizeOverThePlot()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, Title = "Revenue", ChartTitleFontSize = 36,
                TitleOverlay = true, ShowLegend = false
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A", "B"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] }],
                PlotArea = new PlotRect(28, 28, 344, 244), TextMeasurer = new AvaloniaTextMeasurer(),
                ChartWidth = 400, ChartHeight = 300
            });
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 400, 300);
            canvas.Children.OfType<TextBlock>().Single(t => t.Text == "Revenue").FontSize.Should().Be(36);
        }, CancellationToken.None);
    }
}
