using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Drawing;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ChartPlotClippingVisualTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task TrendlinesOverlayLaterSeriesAndKeepAnnotationsOutsidePlotClip() => Session.Dispatch(() =>
    {
        var chart = new ChartModel { Type = ChartType.Column, ShowLegend = false };
        var layout = new ChartLayout
        {
            Type = chart.Type, PlotArea = new LayoutRect(40, 40, 140, 100),
            Series =
            [
                new SeriesLayout
                {
                    SeriesIndex = 0, Kind = SeriesGeometryKind.Columns,
                    Bars = [new SeriesBar(0, 75, new LayoutRect(60, 90, 30, 50))],
                    Trendline = new TrendlineLayout
                    {
                        Fit = TrendlineFitKind.Linear, Points = [new(50, 80), new(170, 90)],
                        Style = new ChartModel { TrendlineThickness = 2 },
                        AnnotationLines = ["Primary"], AnnotationAnchor = new(8, 8)
                    },
                    AdditionalTrendlines = [new TrendlineLayout
                    {
                        Fit = TrendlineFitKind.Linear, Points = [new(50, 90), new(170, 100)],
                        Style = new ChartModel { TrendlineThickness = 4 }
                    }]
                },
                new SeriesLayout
                {
                    SeriesIndex = 1, Kind = SeriesGeometryKind.Columns,
                    Bars = [new SeriesBar(0, 80, new LayoutRect(65, 75, 35, 65))]
                }
            ]
        };
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 240, 200);
        var lastBar = canvas.Children.OfType<Rectangle>().Single(r => r.Width == 35 && r.Height == 65);
        var lines = canvas.Children.OfType<Polyline>().ToArray();
        lines.Length.Should().Be(2);
        lines[0].StrokeThickness.Should().Be(2);
        lines[1].StrokeThickness.Should().Be(4);
        canvas.Children.IndexOf(lines[0]).Should().BeGreaterThan(canvas.Children.IndexOf(lastBar));
        canvas.Children.IndexOf(lines[1]).Should().BeGreaterThan(canvas.Children.IndexOf(lines[0]));
        lines.Should().OnlyContain(line => line.Clip is RectangleGeometry);
        var annotation = canvas.Children.OfType<TextBlock>().Single(t => t.Text == "Primary");
        annotation.Clip.Should().BeNull();
        canvas.Children.IndexOf(annotation).Should().BeGreaterThan(canvas.Children.IndexOf(lines[0]));
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task ClippingPreservesPrimitiveCoordinatesAndAnnotationPaintOrder() => Session.Dispatch(() =>
    {
        var chart = new ChartModel { Type = ChartType.Column, ShowLegend = false };
        var plot = new LayoutRect(40, 40, 140, 100);
        var layout = new ChartLayout
        {
            Type = chart.Type, PlotArea = plot,
            Series = [new SeriesLayout
            {
                SeriesIndex = 0, Kind = SeriesGeometryKind.Columns,
                Bars = [new SeriesBar(0, 75, new LayoutRect(60, 90, 30, 100))],
                Trendline = new TrendlineLayout
                {
                    Fit = TrendlineFitKind.Linear, Points = [new(10, 70), new(220, 110)],
                    AnnotationLines = ["y = x"], AnnotationAnchor = new(8, 8),
                },
            }],
            DataLabels = [new DataLabelBox(0, 0, "Outside label", new(200, 30), new(185, 15, 50, 20))],
        };
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 240, 200);
        var bar = canvas.Children.OfType<Rectangle>().Single(r => r.Width == 30 && r.Height == 100);
        Canvas.GetLeft(bar).Should().Be(60);
        Canvas.GetTop(bar).Should().Be(90);
        bar.Height.Should().Be(100, "clipping must not clamp or mutate the layout's data geometry");
        var clip = bar.Clip.Should().BeOfType<RectangleGeometry>().Subject;
        clip.Rect.Should().Be(new global::Avalonia.Rect(-20, -50, 140, 100));
        var stroke = canvas.Children.OfType<Polyline>().Single();
        stroke.Points[0].Should().Be(new global::Avalonia.Point(10, 70));
        stroke.Clip.Should().BeOfType<RectangleGeometry>();
        var annotation = canvas.Children.OfType<TextBlock>().Single(t => t.Text == "y = x");
        var label = canvas.Children.OfType<Canvas>().Single(c =>
            c.Children.OfType<TextBlock>().Any(t => t.Text == "Outside label"));
        annotation.Clip.Should().BeNull("trendline text can be positioned separately from its stroke");
        label.Clip.Should().BeOfType<RectangleGeometry>("Cartesian data labels are bounded by the plot");
        canvas.Children.IndexOf(stroke).Should().BeGreaterThan(canvas.Children.IndexOf(bar));
        canvas.Children.IndexOf(annotation).Should().BeGreaterThan(canvas.Children.IndexOf(stroke));
        canvas.Children.IndexOf(label).Should().BeGreaterThan(canvas.Children.IndexOf(annotation));
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(ChartType.Column, false, 0, true)]
    [InlineData(ChartType.Column, false, 45, true)]
    [InlineData(ChartType.Column, true, 45, false)]
    [InlineData(ChartType.Pie, false, 45, false)]
    public Task DataLabelClipping_RespectsRotationAndOverflowSetting(
        ChartType type, bool allowOverflow, double angle, bool expectClip) => Session.Dispatch(() =>
    {
        var chart = new ChartModel { Type = type, ShowDataLabelsOverMaximum = allowOverflow, DataLabelAngle = angle };
        var layout = new ChartLayout
        {
            Type = type, PlotArea = new LayoutRect(40, 40, 140, 100), Series = [],
            DataLabels = [new DataLabelBox(0, 0, "Boundary", new(100, 42), new(75, 32, 50, 20))]
        };
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 240, 200);
        var label = canvas.Children.OfType<Canvas>().Single(c =>
            c.Children.OfType<TextBlock>().Any(t => t.Text == "Boundary"));
        if (!expectClip)
            label.Clip.Should().BeNull();
        else
        {
            var clip = label.Clip.Should().BeAssignableTo<Geometry>().Subject;
            clip.FillContains(new global::Avalonia.Point(25, 10)).Should().BeTrue();
            // Map a point ten pixels above the anchor into the rotated label's coordinates.
            var radians = -angle * Math.PI / 180;
            clip.FillContains(new global::Avalonia.Point(
                25 + 10 * Math.Sin(radians), 10 - 10 * Math.Cos(radians))).Should().BeFalse();
        }
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(ChartType.ThreeDColumn)]
    [InlineData(ChartType.ThreeDBar)]
    [InlineData(ChartType.ThreeDLine)]
    [InlineData(ChartType.ThreeDArea)]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.Radar)]
    public Task NonCartesianAndProjectedFamilies_KeepTheirExistingVisualExtents(ChartType type) => Session.Dispatch(() =>
    {
        var chart = new ChartModel { Type = type, ShowLegend = false };
        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A", "B"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [2, 4] }],
            PlotArea = new PlotRect(40, 40, 140, 100), ChartWidth = 240, ChartHeight = 200,
            TextMeasurer = new AvaloniaTextMeasurer(),
        });
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 240, 200);
        canvas.Children.OfType<Shape>().Should().NotBeEmpty();
        canvas.Children.OfType<Shape>().Should().OnlyContain(shape => shape.Clip == null);
        return true;
    }, CancellationToken.None);
}
