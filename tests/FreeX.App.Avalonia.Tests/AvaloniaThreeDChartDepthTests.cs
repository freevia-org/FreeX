using System.Threading;
using System.Threading.Tasks;

using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;

using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Regression coverage for the Office-style projected facets on native 3-D bars/columns.</summary>
[Collection("AvaloniaHeadless")]
public sealed class AvaloniaThreeDChartDepthTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task NegativeThreeDBar_ProjectsTowardTheNegativeValueAxis()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.ThreeDBar, ShowLegend = false };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["Negative", "Positive"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Revenue", Values = [-10, 10] }],
                PlotArea = new PlotRect(0, 0, 300, 200), TextMeasurer = new AvaloniaTextMeasurer()
            });
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
            var negative = layout.Series.Single().Bars.Single(bar => bar.Value < 0).Rect;
            var positive = layout.Series.Single().Bars.Single(bar => bar.Value > 0).Rect;
            var facets = canvas.Children.OfType<Polygon>().ToArray();
            facets.Should().HaveCount(4);
            facets.Take(2).SelectMany(polygon => polygon.Points).Min(point => point.X).Should().BeLessThan(negative.Left);
            facets.Skip(2).SelectMany(polygon => polygon.Points).Max(point => point.X).Should().BeGreaterThan(positive.Right);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(ChartType.ThreeDColumn)]
    [InlineData(ChartType.ThreeDBar)]
    public async Task NativeThreeDRectangularCharts_render_top_and_side_facets(ChartType type)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = type, ShowLegend = false };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["Q1", "Q2"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Revenue", Values = [120, 200] }],
                PlotArea = new PlotRect(0, 0, 300, 200),
                TextMeasurer = new AvaloniaTextMeasurer(),
            });

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);

            canvas.Children.OfType<Polygon>().Should().HaveCount(4,
                "each 3-D bar/column front face must receive one top and one side depth facet");
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(ChartType.ThreeDColumn)]
    [InlineData(ChartType.ThreeDBar)]
    public async Task NativeThreeDRectangularCharts_apply_series_fill_alpha_to_front_and_depth_facets(ChartType type)
    {
        await Session.Dispatch(() =>
        {
            const byte expectedAlpha = 102; // 40% authored FillAlpha
            var chart = new ChartModel
            {
                Type = type,
                ShowLegend = false,
                SeriesFormats = [new ChartSeriesFormat(SeriesIndex: 0, FillColor: new CellColor(0x44, 0x72, 0xC4), FillAlpha: 0.4)],
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["Q1", "Q2"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Revenue", Values = [120, 200] }],
                PlotArea = new PlotRect(0, 0, 300, 200),
                TextMeasurer = new AvaloniaTextMeasurer(),
            });

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
            var facets = canvas.Children.OfType<Polygon>().ToArray();
            var frontFaces = canvas.Children.OfType<Rectangle>()
                .Where(face => face.Fill is ISolidColorBrush brush && brush.Color.A == expectedAlpha)
                .ToArray();

            facets.Should().HaveCount(4);
            frontFaces.Should().HaveCount(2);
            foreach (var face in facets)
                ((ISolidColorBrush)face.Fill!).Color.A.Should().Be(expectedAlpha);
            foreach (var face in frontFaces)
                ((ISolidColorBrush)face.Fill!).Color.A.Should().Be(expectedAlpha);
        }, CancellationToken.None);
    }
}
