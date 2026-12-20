using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using FluentAssertions;

using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartDeviationBarTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task UpDownBars_RenderAtLayoutBoundsWithAuthoredColors() =>
        Session.Dispatch(() =>
        {
            var chart = CreateChart();
            var layout = ChartLayoutEngine.Layout(Request(chart));
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);

            layout.DeviationBars.Should().HaveCount(2, "equal and missing pairs have no deviation");
            var category = layout.CategoryAxis!.Scale;
            var value = layout.ValueAxis!.Scale;
            var rising = layout.DeviationBars.Single(bar => bar.IsRising);
            var falling = layout.DeviationBars.Single(bar => !bar.IsRising);
            rising.Rect.Center.X.Should().BeApproximately(category.Transform(0), 0.01);
            falling.Rect.Center.X.Should().BeApproximately(category.Transform(1), 0.01);
            rising.Rect.Top.Should().BeApproximately(Math.Min(value.Transform(2), value.Transform(8)), 0.01);
            rising.Rect.Bottom.Should().BeApproximately(Math.Max(value.Transform(2), value.Transform(8)), 0.01);
            falling.Rect.Height.Should().BeApproximately(rising.Rect.Height, 0.01);
            var colors = new[] { Color.FromRgb(20, 180, 40), Color.FromRgb(220, 30, 50) };
            foreach (var color in colors)
            {
                var bar = layout.DeviationBars.Single(b =>
                    Color.FromRgb(b.FillColor.R, b.FillColor.G, b.FillColor.B) == color);
                var rect = bar.Rect;
                rect.Width.Should().BeGreaterThan(0);
                rect.Height.Should().BeGreaterThan(0);
                canvas.Children.OfType<Rectangle>().Count(shape =>
                    shape.Fill is ISolidColorBrush brush && brush.Color == color &&
                    Math.Abs(Canvas.GetLeft(shape) - rect.Left) < 0.01 &&
                    Math.Abs(Canvas.GetTop(shape) - rect.Top) < 0.01 &&
                    Math.Abs(shape.Width - rect.Width) < 0.01 &&
                    Math.Abs(shape.Height - rect.Height) < 0.01).Should().Be(1);
            }

            return true;
        }, CancellationToken.None);

    [Fact]
    public Task DisabledOrComboLineSeries_DoNotRenderDeviationBars() =>
        Session.Dispatch(() =>
        {
            var chart = CreateChart();
            chart.ShowUpDownBars = false;
            var disabled = ChartLayoutEngine.Layout(Request(chart));
            disabled.DeviationBars.Should().BeEmpty();

            chart.ShowUpDownBars = true;
            chart.UseComboLineForSecondarySeries = true;
            chart.ComboLineSeriesIndexes = [1];
            var combo = ChartLayoutEngine.Layout(Request(chart));
            combo.DeviationBars.Should().BeEmpty("a line overlay is not a second column series");
            HasDeviationColor(new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(combo, 300, 200)).Should().BeFalse();
            return true;
        }, CancellationToken.None);

    private static bool HasDeviationColor(Canvas canvas) =>
        canvas.Children.OfType<Rectangle>().Any(shape =>
            shape.Fill is ISolidColorBrush brush &&
            (brush.Color == Color.FromRgb(20, 180, 40) || brush.Color == Color.FromRgb(220, 30, 50)));

    private static ChartModel CreateChart() => new()
    {
        Type = ChartType.Column,
        ShowLegend = false,
        ShowUpDownBars = true,
        UpBarFillColor = new CellColor(20, 180, 40),
        DownBarFillColor = new CellColor(220, 30, 50),
    };

    private static ChartLayoutRequest Request(ChartModel chart) => new()
    {
        Chart = chart,
        Categories = ["Up", "Down", "Equal", "Missing"],
        Series =
        [
            new ChartSeriesData { SeriesIndex = 0, Name = "First", Values = [2, 8, 4, null] },
            new ChartSeriesData { SeriesIndex = 1, Name = "Last", Values = [8, 2, 4, 5] },
        ],
        PlotArea = new PlotRect(0, 0, 300, 200),
        TextMeasurer = new AvaloniaTextMeasurer(),
    };
}
