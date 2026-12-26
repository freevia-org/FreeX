using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Drawing;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ChartPlotBorderRenderingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(ChartType.Histogram)]
    [InlineData(ChartType.Waterfall)]
    [InlineData(ChartType.Column)]
    public async Task PlotOutlineUsesChartTypeDefaultAndHonorsExplicitColor(ChartType type)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = type, ShowLegend = false };
            var layout = new ChartLayout { Type = type, PlotArea = new LayoutRect(40, 30, 200, 100), Series = [] };
            Rectangle Plot() => new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 180)
                .Children.OfType<Rectangle>().Single(rect => rect.Width == 200 && rect.Height == 100);

            Assert.Equal(type == ChartType.Column ? 1 : 0, Plot().StrokeThickness);
            chart.PlotAreaBorderColor = new CellColor(12, 34, 56);
            var explicitPlot = Plot();
            Assert.Equal(1, explicitPlot.StrokeThickness);
            Assert.Equal(Color.FromRgb(12, 34, 56), Assert.IsAssignableFrom<ISolidColorBrush>(explicitPlot.Stroke).Color);
            chart.PlotAreaNoLine = true;
            Assert.Equal(0, Plot().StrokeThickness);
        }, CancellationToken.None);
    }
}
