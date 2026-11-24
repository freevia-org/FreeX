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
    public async Task Surface_renders_filled_contour_bands_and_value_legend()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Surface, ShowLegend = true };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["Q1", "Q2", "Q3"],
                Series =
                [
                    new ChartSeriesData { SeriesIndex = 0, Name = "North", Values = [0, 20, 40] },
                    new ChartSeriesData { SeriesIndex = 1, Name = "South", Values = [40, 20, 0] },
                    new ChartSeriesData { SeriesIndex = 2, Name = "West", Values = [0, 20, 40] },
                ],
                PlotArea = new PlotRect(0, 0, 300, 200),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };

            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);

            layout.Series.Should().ContainSingle().Which.SurfaceFacets.Should().HaveCountGreaterThan(1);
            layout.SurfaceColorLegend.Entries.Should().NotBeEmpty();
            canvas.Children.OfType<Polygon>().Should().Contain(polygon => polygon.Points.Count >= 3,
                "a filled contour chart paints interpolated value bands");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SurfaceWireframe_renders_contour_lines_without_filled_bands()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.SurfaceWireframe, ShowLegend = true };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["Q1", "Q2", "Q3"],
                Series =
                [
                    new ChartSeriesData { SeriesIndex = 0, Name = "North", Values = [0, 20, 40] },
                    new ChartSeriesData { SeriesIndex = 1, Name = "South", Values = [40, 20, 0] },
                    new ChartSeriesData { SeriesIndex = 2, Name = "West", Values = [0, 20, 40] },
                ],
                PlotArea = new PlotRect(0, 0, 300, 200),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };

            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);

            layout.Series.Should().ContainSingle().Which.SurfaceContourLines.Should().NotBeEmpty();
            layout.Series[0].SurfaceFacets.Should().BeEmpty();
            layout.SurfaceColorLegend.Entries.Should().NotBeEmpty();
            canvas.Children.OfType<Polygon>().Should().BeEmpty("wireframe contours have no filled surface bands");
            canvas.Children.OfType<Line>().Should().NotBeEmpty("equal-value contours are rendered as isolines");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ThreeDSurface_renders_projected_facets_and_category_and_series_axis_labels()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.ThreeDSurface, ShowLegend = true };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["Q1", "Q2"],
                Series =
                [
                    new ChartSeriesData { SeriesIndex = 0, Name = "North", Values = [0, 30] },
                    new ChartSeriesData { SeriesIndex = 1, Name = "South", Values = [10, 40] },
                ],
                PlotArea = new PlotRect(0, 0, 300, 200),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };
            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);

            layout.Series.Should().ContainSingle().Which.SurfaceFacets.Should().HaveCountGreaterThan(1);
            canvas.Children.OfType<Polygon>().Should().Contain(polygon => polygon.Points.Count >= 3,
                "band clipping creates filled surface polygons");
            canvas.Children.OfType<Line>().Should().NotBeEmpty("the projected chart keeps its 3-D axis frame");
            var labels = canvas.Children.OfType<TextBlock>().Select(label => label.Text).ToArray();
            labels.Should().Contain(["Q1", "Q2", "North", "South", "0-5", "35-40"],
                "axis labels and the color-range legend remain readable");
            labels.Any(label => double.TryParse(label, out _)).Should().BeTrue("numeric value ticks remain on the value axis");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ThreeDSurface_renders_depth_axis_label_when_there_is_one_series()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.ThreeDSurface, ShowLegend = false };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["Q1", "Q2"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Only series", Values = [10, 30] }],
                PlotArea = new PlotRect(0, 0, 300, 200),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };
            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);

            layout.SurfaceSeriesAxisLabels.Should().ContainSingle().Which.Text.Should().Be("Only series");
            canvas.Children.OfType<TextBlock>().Select(label => label.Text).Should().Contain("Only series");
        }, CancellationToken.None);
    }
}
