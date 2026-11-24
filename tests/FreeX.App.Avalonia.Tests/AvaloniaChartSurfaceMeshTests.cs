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
public sealed class AvaloniaChartSurfaceMeshTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ThreeDSurface_renders_projected_facets_and_category_and_series_axis_labels()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.ThreeDSurface, ShowLegend = false };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["Q1", "Q2"],
                Series =
                [
                    new ChartSeriesData { SeriesIndex = 0, Name = "North", Values = [10, 30] },
                    new ChartSeriesData { SeriesIndex = 1, Name = "South", Values = [20, 40] },
                ],
                PlotArea = new PlotRect(0, 0, 300, 200),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };
            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);

            layout.Series.Should().ContainSingle().Which.SurfaceFacets.Should().ContainSingle();
            canvas.Children.OfType<Polygon>().Should().Contain(polygon => polygon.Points.Count == 4,
                "the 2-by-2 data matrix forms one four-corner mesh facet");
            canvas.Children.OfType<Line>().Should().NotBeEmpty("the projected chart keeps its 3-D axis frame");
            canvas.Children.OfType<TextBlock>().Select(label => label.Text).Should()
                .Contain(["Q1", "Q2", "North", "South"], "the two horizontal dimensions must remain readable");
        }, CancellationToken.None);
    }
}
