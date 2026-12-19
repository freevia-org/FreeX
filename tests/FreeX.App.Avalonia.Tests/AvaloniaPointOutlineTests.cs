using System.Threading;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaPointOutlineTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Pie)]
    public async Task Render_UsesIndividualPointOutlineAndSuppressesAnother(ChartType type)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = type, ShowLegend = false,
                PointFillColors = [
                    new ChartPointFillFormat(0, 0, StrokeColor: new CellColor(210, 30, 40), StrokeThickness: 2, StrokeAlpha: 0.4),
                    new ChartPointFillFormat(0, 1, NoLine: true)]
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A", "B", "C"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20, 30] }],
                PlotArea = new PlotRect(0, 0, 300, 200), TextMeasurer = new AvaloniaTextMeasurer()
            });
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
            var shapes = canvas.Children.OfType<Shape>().Where(s => s is Rectangle or global::Avalonia.Controls.Shapes.Path).ToList();
            var outlined = shapes.Where(s => s.Stroke is ISolidColorBrush b && b.Color.R == 210 &&
                b.Color.G == 30 && b.Color.B == 40).ToList();
            outlined.Should().ContainSingle();
            outlined[0].StrokeThickness.Should().Be(2);
            ((ISolidColorBrush)outlined[0].Stroke!).Color.A.Should().Be(102);
            shapes.Should().Contain(s => s.Stroke == null, "the second point has no outline");
        }, CancellationToken.None);
    }
}
