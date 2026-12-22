using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ChartAxisRuleExtentTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(ChartType.Column, 1, false)]
    [InlineData(ChartType.Column, 3, false)]
    [InlineData(ChartType.Column, 3, true)]
    [InlineData(ChartType.Bar, 1, false)]
    [InlineData(ChartType.Bar, 3, false)]
    [InlineData(ChartType.Bar, 3, true)]
    public async Task CategoryAxisRuleSpansTheScaleInsteadOfTheTickCenters(ChartType type, int count, bool reversed)
    {
        await Session.Dispatch(() =>
        {
            var color = new CellColor(12, 34, 56);
            var chart = new ChartModel
            {
                Type = type, ShowLegend = false,
                XAxisLineColor = color, YAxisLineColor = color,
                XAxisReverseOrder = reversed, YAxisReverseOrder = reversed
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart,
                Categories = Enumerable.Range(1, count).Select(i => $"Category {i}").ToArray(),
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = Enumerable.Range(1, count).Select(i => (double?)i).ToArray() }],
                PlotArea = new PlotRect(40, 35, 240, 150),
                TextMeasurer = new AvaloniaTextMeasurer(),
                ChartWidth = 340, ChartHeight = 250
            });
            var axis = Assert.IsType<AxisLayout>(layout.CategoryAxis);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 340, 250);
            var min = Math.Min(axis.Scale.ScreenMin, axis.Scale.ScreenMax);
            var max = Math.Max(axis.Scale.ScreenMin, axis.Scale.ScreenMax);
            var vertical = axis.Side is AxisSide.Left or AxisSide.Right;
            static bool Near(double a, double b) => Math.Abs(a - b) < 1e-8;

            var rule = canvas.Children.OfType<Line>().Where(line =>
            {
                if (line.Stroke is not ISolidColorBrush brush || brush.Color != Color.FromRgb(12, 34, 56))
                    return false;
                var start = line.StartPoint;
                var end = line.EndPoint;
                return vertical
                    ? Near(start.X, axis.LinePosition) && Near(end.X, axis.LinePosition) &&
                      Near(Math.Min(start.Y, end.Y), min) && Near(Math.Max(start.Y, end.Y), max)
                    : Near(start.Y, axis.LinePosition) && Near(end.Y, axis.LinePosition) &&
                      Near(Math.Min(start.X, end.X), min) && Near(Math.Max(start.X, end.X), max);
            });
            Assert.Single(rule);
        }, CancellationToken.None);
    }
}
