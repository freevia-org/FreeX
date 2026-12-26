using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using FluentAssertions;
using Free.Shared.Drawing;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

public sealed partial class AdvancedChartFamilyPixelTests
{
    private static readonly CellColor ClippingInk = new(230, 0, 230);
    private static readonly LayoutRect ClippingPlot = new(40, 40, 140, 100);

    [Fact]
    public Task ColumnWithPositiveManualMinimum_DoesNotPaintThroughCategoryLabels() => Session.Dispatch(() =>
    {
        var chart = ClippingModel(ChartType.Column);
        chart.YAxisMinimum = 50;
        chart.YAxisMaximum = 100;
        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [75] }],
            PlotArea = new PlotRect(40, 40, 140, 100), ChartWidth = 240, ChartHeight = 200,
            TextMeasurer = new AvaloniaTextMeasurer(),
        });
        layout.Series[0].Bars[0].Rect.Bottom.Should().BeGreaterThan(layout.PlotArea.Bottom,
            "the painter must clip extrapolated geometry, preserving the original data coordinates");
        AssertPlotClipped(chart, layout);
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData("line")]
    [InlineData("area")]
    [InlineData("bar")]
    [InlineData("error")]
    [InlineData("additional-error")]
    [InlineData("trendline")]
    [InlineData("additional-trendline")]
    [InlineData("deviation")]
    public Task CartesianInk_CrossesPlotWithoutPaintingMargins(string kind) => Session.Dispatch(() =>
    {
        var chart = ClippingModel(kind == "area" ? ChartType.Area : kind == "bar" ? ChartType.Bar : ChartType.Line);
        var points = new[] { new SeriesPoint(0, 0, 0, new LayoutPoint(10, 70)), new SeriesPoint(1, 1, 1, new LayoutPoint(220, 110)) };
        var trend = new TrendlineLayout { Fit = TrendlineFitKind.Linear, Points = [new(10, 70), new(220, 110)] };
        var error = new ErrorBarLayout
        {
            Whiskers = [new ErrorBarWhisker(0, new(110, 90), new(110, 10), new(110, 180), true, true,
                new(100, 10), new(120, 10), new(100, 180), new(120, 180))], EndCaps = true,
        };
        var series = new SeriesLayout
        {
            SeriesIndex = 0,
            Kind = kind == "area" ? SeriesGeometryKind.Area : kind == "bar" ? SeriesGeometryKind.Bars : SeriesGeometryKind.Line,
            Points = kind is "line" or "area" ? points : [], AreaBaseline = 180,
            Bars = kind == "bar" ? [new SeriesBar(0, 10, new LayoutRect(10, 70, 210, 30))] : [],
            ErrorBars = kind == "error" ? error : null,
            AdditionalErrorBars = kind == "additional-error" ? [error] : [],
            Trendline = kind == "trendline" ? trend : null,
            AdditionalTrendlines = kind == "additional-trendline" ? [trend] : [],
        };
        var layout = new ChartLayout
        {
            Type = chart.Type, PlotArea = ClippingPlot, Series = [series],
            DeviationBars = kind == "deviation" ? [new ChartDeviationBar(new LayoutRect(100, 10, 20, 170), ClippingInk, true)] : [],
        };
        AssertPlotClipped(chart, layout);
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(ChartMarkerStyle.Circle)]
    [InlineData(ChartMarkerStyle.Square)]
    [InlineData(ChartMarkerStyle.Diamond)]
    public Task MarkerStraddlingPlotEdge_ClipsInItsOwnCoordinates(ChartMarkerStyle marker) => Session.Dispatch(() =>
    {
        var chart = ClippingModel(ChartType.Scatter);
        chart.SeriesFormats = [new ChartSeriesFormat(0, FillColor: ClippingInk, StrokeColor: ClippingInk, MarkerStyle: marker, MarkerSize: 20)];
        var layout = new ChartLayout
        {
            Type = chart.Type, PlotArea = ClippingPlot,
            Series = [new SeriesLayout { SeriesIndex = 0, Kind = SeriesGeometryKind.ScatterPoints,
                Points = [new SeriesPoint(0, 0, 0, new LayoutPoint(38, 90))] }],
        };
        AssertPlotClipped(chart, layout);
        return true;
    }, CancellationToken.None);

    private static ChartModel ClippingModel(ChartType type) => new()
    {
        Type = type, ShowLegend = false, ErrorBarColor = ClippingInk, ErrorBarThickness = 3,
        TrendlineColor = ClippingInk, TrendlineThickness = 3, UpBarFillColor = ClippingInk,
        SeriesFormats = [new ChartSeriesFormat(0, FillColor: ClippingInk, StrokeColor: ClippingInk, StrokeThickness: 3)],
    };

    private static void AssertPlotClipped(ChartModel chart, ChartLayout layout)
    {
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 240, 200);
        canvas.Measure(new Size(240, 200));
        canvas.Arrange(new Rect(0, 0, 240, 200));
        using var rendered = new RenderTargetBitmap(new PixelSize(240, 200), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream(); rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray());
        bitmap.Should().NotBeNull();
        var inside = 0; var outside = 0;
        for (var y = 0; y < bitmap!.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (!(pixel.Red > 180 && pixel.Blue > 180 && pixel.Green < 180)) continue;
            if (x + .5 >= layout.PlotArea.Left && x + .5 <= layout.PlotArea.Right &&
                y + .5 >= layout.PlotArea.Top && y + .5 <= layout.PlotArea.Bottom) inside++;
            else outside++;
        }
        inside.Should().BeGreaterThan(10, "crossing segments and partially visible markers must retain their visible ink");
        outside.Should().Be(0, "data ink must not cover axis labels or chart margins");
    }
}
