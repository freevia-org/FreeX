using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FluentAssertions;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ChartVerticalTitleSpacingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(null)]
    [InlineData(0d)]
    [InlineData(2700000d)]
    public async Task VerticalTitleClearsWideTickLabels(double? rotation)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                YAxisTitle = "Revenue",
                YAxisTitleRotation = rotation,
                YAxisNumberFormatCode = "\"USD \"0.00\" per unit\"",
                ShowLegend = false
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["A", "B"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "S", Values = [1000, 2000] }],
                PlotArea = new PlotRect(40, 20, 320, 180),
                ChartWidth = 380,
                ChartHeight = 230,
                TextMeasurer = new AvaloniaTextMeasurer()
            };
            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 380, 230);
            var title = canvas.Children.OfType<TextBlock>().Single(t => t.Text == "Revenue");
            title.Measure(Size.Infinity);
            var labels = canvas.Children.OfType<TextBlock>()
                .Where(t => t.Text?.Contains("per unit") == true).ToArray();
            labels.Should().NotBeEmpty();
            foreach (var label in labels)
                label.Measure(Size.Infinity);
            var labelLeft = labels.Min(label => Canvas.GetLeft(label));

            double titleLeft;
            double titleRight;
            if (rotation is null)
            {
                titleLeft = Canvas.GetLeft(title);
                titleRight = titleLeft + title.DesiredSize.Height;
            }
            else
            {
                var size = ChartAxisTitleStyle.RotatedSize(title.DesiredSize.Width, title.DesiredSize.Height, rotation.Value / 60000);
                var center = Canvas.GetLeft(title) + title.DesiredSize.Width / 2;
                titleLeft = center - size.Width / 2;
                titleRight = center + size.Width / 2;
            }
            titleRight.Should().BeLessThan(labelLeft, "the vertical title belongs outside the tick labels");
            titleLeft.Should().BeGreaterThanOrEqualTo(0, "the title must remain inside the chart frame");
        }, CancellationToken.None);
    }
}
