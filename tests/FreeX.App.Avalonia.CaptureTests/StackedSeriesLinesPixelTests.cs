using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using FluentAssertions;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

public sealed partial class AdvancedChartFamilyPixelTests
{
    [Theory]
    [InlineData(ChartType.StackedColumn)]
    [InlineData(ChartType.PercentStackedColumn)]
    [InlineData(ChartType.StackedBar)]
    [InlineData(ChartType.PercentStackedBar)]
    public Task StackedSeriesLinesAreVisibleOnlyWhenEnabled(ChartType type) => Session.Dispatch(() =>
    {
        int CountLinePixels(bool show)
        {
            const int width = 400, height = 280;
            var chart = new ChartModel
            {
                Type = type, ShowLegend = false, ShowSeriesLines = show,
                SeriesLineColor = new CellColor(220, 0, 0), SeriesLineThickness = 3,
                SeriesLineDashStyle = ChartLineDashStyle.Dash
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A", "B", "C"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20, 15] },
                    new ChartSeriesData { SeriesIndex = 1, Values = [8, 12, 9] }],
                PlotArea = new PlotRect(40, 20, 320, 220), ChartWidth = width, ChartHeight = height,
                TextMeasurer = new AvaloniaTextMeasurer()
            });
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, width, height);
            canvas.Measure(new Size(width, height));
            canvas.Arrange(new Rect(0, 0, width, height));
            using var rendered = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            rendered.Render(canvas);
            using var png = new MemoryStream();
            rendered.Save(png);
            using var bitmap = SKBitmap.Decode(png.ToArray())!;
            return bitmap.Pixels.Count(pixel => pixel.Red > 160 && pixel.Green < 70 && pixel.Blue < 70);
        }

        CountLinePixels(false).Should().Be(0);
        CountLinePixels(true).Should().BeGreaterThan(30);
        return true;
    }, CancellationToken.None);
}
