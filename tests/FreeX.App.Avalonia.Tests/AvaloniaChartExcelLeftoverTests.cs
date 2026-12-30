using System.Threading;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;

using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

using FluentAssertions;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Avalonia side of the Excel visual leftovers: scatter lines/curves, marker size in points, default axis lines,
/// the radar grid and the right-hand axis title. Excel references come from COM / Chart.Export of the same chart.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartExcelLeftoverTests
{
    [Fact]
    public async Task Stacked_columns_paint_scatter_markers_above_later_columns()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.StackedColumn, ShowLegend = false, ComboScatterSeriesIndexes = [1]
            };
            var canvas = Render(chart, ["A", "B"],
                new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] },
                new ChartSeriesData { SeriesIndex = 1, Values = [12, 22] },
                new ChartSeriesData { SeriesIndex = 2, Values = [5, 6] });

            var children = canvas.Children.ToList();
            var markers = children.OfType<Ellipse>().ToArray();
            markers.Should().HaveCount(2);
            var columnIndexes = children.Select((child, index) => (child, index))
                .Where(entry => entry.child is Rectangle rectangle && rectangle.Width < 250)
                .Select(entry => entry.index).ToArray();
            columnIndexes.Should().HaveCount(4);
            children.FindIndex(child => child is Ellipse).Should().BeGreaterThan(columnIndexes.Max());
        }, CancellationToken.None);
    }

    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    private static ChartLayoutRequest Request(ChartModel chart, IReadOnlyList<string> categories, IReadOnlyList<ChartSeriesData> series) =>
        new()
        {
            Chart = chart,
            Categories = categories,
            Series = series,
            PlotArea = new PlotRect(28, 28, 584, 344),
            TextMeasurer = new AvaloniaTextMeasurer(),
            ChartWidth = 640,
            ChartHeight = 400,
        };

    private static Canvas Render(ChartModel chart, IReadOnlyList<string> categories, params ChartSeriesData[] series)
    {
        var layout = ChartLayoutEngine.Layout(Request(chart, categories, series));
        return (Canvas)new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 640, 400);
    }

    private static ChartSeriesData Scatter(int index) =>
        new() { SeriesIndex = index, Name = "North", Values = [12, 19, 14, 22, 17], XValues = [1, 2.5, 4, 5.5, 7] };

    [Fact]
    public void Excel_marker_size_is_a_diameter_in_points()
    {
        // Excel's default marker (size 5) is 5 pt = 6.67 DIP wide: a 3.33 DIP radius.
        AvaloniaChartRenderer.MarkerRadiusFor(5).Should().BeApproximately(10.0 / 3.0, 1e-9);
        AvaloniaChartRenderer.MarkerRadiusFor(10).Should().BeApproximately(20.0 / 3.0, 1e-9);
        AvaloniaChartRenderer.MarkerRadiusFor(null).Should().BeApproximately(10.0 / 3.0, 1e-9, "unset uses Excel's 5-point default");
        AvaloniaChartRenderer.MarkerRadiusFor(0).Should().BeApproximately(2.0 / 3.0, 1e-9, "WPF clamps sizes below 1 point");
        AvaloniaChartRenderer.MarkerRadiusFor(45).Should().BeApproximately(20, 1e-9, "WPF clamps sizes above 30 points");
    }

    [Theory]
    [InlineData(ChartType.Line, 2)]
    [InlineData(ChartType.Scatter, 1)]
    public async Task Marker_outline_defaults_match_WpfSeriesType(ChartType type, double expectedThickness)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = type, ShowLegend = false };
            chart.SeriesFormats.Add(new ChartSeriesFormat(0, MarkerStyle: ChartMarkerStyle.Circle));
            var series = type == ChartType.Scatter
                ? Scatter(0)
                : new ChartSeriesData { SeriesIndex = 0, Name = "North", Values = [12, 19, 14, 22, 17] };

            var markers = Render(chart, ["A", "B", "C", "D", "E"], series).Children
                .OfType<Ellipse>()
                .ToArray();

            markers.Should().HaveCount(5);
            markers.Should().OnlyContain(marker => marker.StrokeThickness == expectedThickness);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(ChartType.Line)]
    [InlineData(ChartType.Scatter)]
    public async Task Marker_outline_uses_authored_series_thickness(ChartType type)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = type, ShowLegend = false };
            chart.SeriesFormats.Add(new ChartSeriesFormat(
                0,
                StrokeThickness: 4,
                MarkerStyle: ChartMarkerStyle.Circle));
            var series = type == ChartType.Scatter
                ? Scatter(0)
                : new ChartSeriesData { SeriesIndex = 0, Name = "North", Values = [12, 19, 14, 22, 17] };

            var markers = Render(chart, ["A", "B", "C", "D", "E"], series).Children
                .OfType<Ellipse>()
                .ToArray();

            markers.Should().HaveCount(5);
            markers.Should().OnlyContain(marker => marker.StrokeThickness == 4);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Scatter_with_lines_draws_the_connecting_polyline()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Scatter, ShowLegend = false };
            chart.SeriesFormats.Add(new ChartSeriesFormat(0, StrokeColor: new CellColor(0x15, 0x60, 0x82), StrokeThickness: 1.5));

            var canvas = Render(chart, [], Scatter(0));

            canvas.Children.OfType<Polyline>().Should().ContainSingle("xlXYScatterLines connects the markers");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Scatter_markers_only_draws_no_polyline()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Scatter, ShowLegend = false };
            chart.SeriesFormats.Add(new ChartSeriesFormat(0, StrokeColor: new CellColor(0x15, 0x60, 0x82), NoLine: true));

            var canvas = Render(chart, [], Scatter(0));

            canvas.Children.OfType<Polyline>().Should().BeEmpty();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Smooth_scatter_polyline_is_the_dense_curve()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Scatter, ShowLegend = false };
            chart.SeriesFormats.Add(new ChartSeriesFormat(0, StrokeColor: new CellColor(0x15, 0x60, 0x82), Smooth: true));

            var canvas = Render(chart, [], Scatter(0));

            canvas.Children.OfType<Polyline>().Single().Points.Should().HaveCountGreaterThan(4 * 16 + 1);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Value_axis_has_no_line_and_category_axis_a_light_grey_one_by_default()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Column, ShowLegend = false };

            var canvas = Render(chart, ["Q1", "Q2", "Q3"], new ChartSeriesData { SeriesIndex = 0, Name = "North", Values = [12, 19, 14] });

            var greyRules = canvas.Children.OfType<Line>()
                .Where(l => l.Stroke is ISolidColorBrush b && b.Color == Color.FromRgb(0xD9, 0xD9, 0xD9))
                .ToList();
            greyRules.Should().Contain(l => l.StartPoint.Y == l.EndPoint.Y, "the category axis rule is light grey");
            greyRules.Should().NotContain(
                l => l.StartPoint.X == l.EndPoint.X && l.StartPoint.X < 40,
                "Excel's default value axis has no vertical rule");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Radar_closing_vertex_does_not_draw_an_extra_marker()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Radar, ShowLegend = false,
                PointMarkerFormats = [new ChartPointMarkerFormat(0, 0, ChartMarkerStyle.Square)]
            };
            var series = new ChartSeriesData { SeriesIndex = 0, Name = "North", Values = [12, 19, 14, 22, 17] };
            var canvas = Render(chart, ["Q1", "Q2", "Q3", "Q4", "Q5"], series);

            canvas.Children.OfType<Ellipse>().Count(e => e.Width <= 10 && e.Height <= 10)
                .Should().Be(4, "only the four points without square overrides use circles");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Radar_draws_circular_grid_rings_and_only_fills_a_filled_radar()
    {
        await Session.Dispatch(() =>
        {
            var series = new ChartSeriesData { SeriesIndex = 0, Name = "North", Values = [12, 19, 14, 22, 17] };
            string[] categories = ["Q1", "Q2", "Q3", "Q4", "Q5"];

            var plain = Render(new ChartModel { Type = ChartType.Radar, ShowLegend = false }, categories, series);
            var filled = Render(new ChartModel { Type = ChartType.Radar, ShowLegend = false, RadarFilled = true }, categories, series);

            // Radar magnitude rings are circles; only xlRadarFilled adds a filled series polygon.
            plain.Children.OfType<Ellipse>().Where(ellipse => ellipse.Width > 10 && ellipse.Height > 10)
                .Should().HaveCount(5, "the 5..25 magnitude rings are circles; marker ellipses are smaller");
            plain.Children.OfType<Polygon>().Should().BeEmpty("xlRadar is an outline");
            filled.Children.OfType<Polygon>().Should().ContainSingle()
                .Which.Fill.Should().NotBe(Brushes.Transparent, "xlRadarFilled fills the series polygon");
            plain.Children.OfType<TextBlock>().Select(t => t.Text).Should().Contain(["Q1", "Q5", "25"]);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Filled_radar_honors_no_fill_even_with_a_stored_fill_color()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Radar, ShowLegend = false, RadarFilled = true };
            chart.SeriesFormats.Add(new ChartSeriesFormat(0, FillColor: new CellColor(210, 30, 50), NoFill: true));
            var series = new ChartSeriesData { SeriesIndex = 0, Name = "North", Values = [12, 19, 14, 22, 17] };

            var canvas = Render(chart, ["A", "B", "C", "D", "E"], series);

            canvas.Children.OfType<Polygon>().Should().BeEmpty();
            canvas.Children.OfType<Polyline>().Should().Contain(line => line.Stroke != null);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Titled_axes_keep_their_titles_inside_the_chart_and_clear_of_the_tick_labels()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Column, ShowLegend = false, XAxisTitle = "Quarter", YAxisTitle = "Revenue ($)" };

            var canvas = Render(chart, ["Q1", "Q2", "Q3"], new ChartSeriesData { SeriesIndex = 0, Name = "North", Values = [12, 19, 14] });

            var title = canvas.Children.OfType<TextBlock>().Single(t => t.Text == "Revenue ($)");
            title.Measure(global::Avalonia.Size.Infinity);
            // The renderer rotates around the title's center. Canvas.Left is the
            // unrotated layout position, which may be negative even when the
            // visible, rotated title is entirely inside the chart.
            var size = ChartAxisTitleStyle.RotatedSize(title.DesiredSize.Width, title.DesiredSize.Height, -90);
            var centerX = Canvas.GetLeft(title) + title.DesiredSize.Width / 2;
            var centerY = Canvas.GetTop(title) + title.DesiredSize.Height / 2;
            var titleLeft = centerX - size.Width / 2;
            var titleRight = centerX + size.Width / 2;
            titleLeft.Should().BeGreaterThanOrEqualTo(0, "the visible title must stay inside the chart");
            (centerY - size.Height / 2).Should().BeGreaterThanOrEqualTo(0);
            (centerY + size.Height / 2).Should().BeLessThanOrEqualTo(400);

            var tickLabels = canvas.Children.OfType<TextBlock>()
                .Where(t => double.TryParse(t.Text, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out _)).ToArray();
            tickLabels.Should().NotBeEmpty();
            titleRight.Should().BeLessThanOrEqualTo(tickLabels.Min(t => Canvas.GetLeft(t)),
                "the visible title must clear the value-axis tick labels");
        }, CancellationToken.None);
    }
}
