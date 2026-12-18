using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaPieLegendFillTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.Doughnut)]
    [InlineData(ChartType.BarOfPie)]
    public Task PieSeriesNoFillAndNoLinePreservePointOverrides(ChartType type) =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = type,
                ShowLegend = true,
                SeriesFormats = [new ChartSeriesFormat(0, NoFill: true, NoLine: true)],
                PointFillColors = [new ChartPointFillFormat(0, 0, new CellColor(200, 30, 40))],
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["A", "B", "C"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2, 3] }],
                PlotArea = new PlotRect(0, 0, 400, 260),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };
            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 400, 260);
            var slices = canvas.Children.OfType<global::Avalonia.Controls.Shapes.Path>().ToArray();
            slices.Should().NotBeEmpty();
            slices.Should().OnlyContain(slice => slice.Stroke == null);
            slices.Select(slice => ((ISolidColorBrush)slice.Fill!).Color.A).Should().Contain((byte)0);
            slices.Select(slice => ((ISolidColorBrush)slice.Fill!).Color).Should().Contain(Color.FromRgb(200, 30, 40));
            foreach (var entry in layout.Legend.Entries)
            {
                var swatch = canvas.Children.OfType<Rectangle>().Single(shape =>
                    Math.Abs(Canvas.GetLeft(shape) - entry.SwatchRect.Left) < 0.01 &&
                    Math.Abs(Canvas.GetTop(shape) - entry.SwatchRect.Top) < 0.01);
                ((ISolidColorBrush)swatch.Fill!).Color.A.Should().Be(entry.SeriesIndex == 0 ? (byte)255 : (byte)0);
            }
            return true;
        }, CancellationToken.None);

    [Theory]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.Doughnut)]
    [InlineData(ChartType.BarOfPie)]
    public Task LegendSwatchesMatchPointAndSeriesFillOpacity(ChartType type) =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = type,
                ShowLegend = true,
                LegendPosition = ChartLegendPosition.Right,
                SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(20, 80, 140), FillAlpha: 0.6)],
                PointFillColors = [new ChartPointFillFormat(0, 0, new CellColor(200, 30, 40), FillAlpha: 0.4)],
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["A", "B", "C"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2, 3] }],
                PlotArea = new PlotRect(0, 0, 400, 260),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };
            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 400, 260);
            Color SwatchColor(int point)
            {
                var rect = layout.Legend.Entries.Single(entry => entry.SeriesIndex == point).SwatchRect;
                var swatch = canvas.Children.OfType<Rectangle>().Single(shape =>
                    Math.Abs(Canvas.GetLeft(shape) - rect.Left) < 0.01 &&
                    Math.Abs(Canvas.GetTop(shape) - rect.Top) < 0.01);
                return ((ISolidColorBrush)swatch.Fill!).Color;
            }

            SwatchColor(0).Should().Be(Color.FromArgb(102, 200, 30, 40));
            SwatchColor(1).Should().Be(Color.FromArgb(153, 20, 80, 140));
            return true;
        }, CancellationToken.None);
}
