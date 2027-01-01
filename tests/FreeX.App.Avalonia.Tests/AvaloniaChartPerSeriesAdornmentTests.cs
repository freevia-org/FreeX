using System.Threading;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;

using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using Free.Shared.Drawing;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Excel stores trendlines and error bars per series. The Avalonia renderer must draw each only on the
/// series that carries it, using that series' own line formatting.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartPerSeriesAdornmentTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    private static ChartLayoutRequest BuildRequest(ChartModel chart) =>
        new()
        {
            Chart = chart,
            Categories = ["A", "B", "C", "D"],
            Series =
            [
                new ChartSeriesData { SeriesIndex = 0, Name = "S0", Values = [1, 2, 3, 4] },
                new ChartSeriesData { SeriesIndex = 1, Name = "S1", Values = [4, 3, 5, 1] },
                new ChartSeriesData { SeriesIndex = 2, Name = "S2", Values = [2, 6, 3, 7] },
            ],
            PlotArea = new PlotRect(0, 0, 300, 200),
            TextMeasurer = new AvaloniaTextMeasurer(),
        };

    [Fact]
    public async Task DisconnectedTrendlineRunsRenderAsSeparatePolylines()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Column, ShowLegend = false };
            var original = ChartLayoutEngine.Layout(BuildRequest(chart));
            var series = original.Series.ToArray();
            series[0] = series[0] with
            {
                Trendline = new TrendlineLayout
                {
                    Fit = default,
                    Points = [new(10, 10), new(20, 20), new(double.NaN, double.NaN), new(80, 20), new(90, 10)]
                }
            };
            var layout = new ChartLayout
            {
                Type = original.Type, PlotArea = original.PlotArea, Series = series,
                CategoryAxis = original.CategoryAxis, ValueAxis = original.ValueAxis
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
            var lines = canvas.Children.OfType<Polyline>().ToArray();
            lines.Should().HaveCount(2);
            lines.Should().OnlyContain(line => line.Points.Count == 2);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Trendline_isDrawnOnlyForTheSeriesThatCarriesIt_withItsOwnThickness()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                ShowLegend = false,
                ShowLinearTrendline = true,
                SeriesTrendlines = [new ChartSeriesTrendline { SeriesIndex = 1, Thickness = 5 }],
            };

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(BuildRequest(chart)), 300, 200);

            var polylines = canvas.Children.OfType<Polyline>().ToList();
            polylines.Should().ContainSingle("only series 1 carries a trendline; columns are rectangles");
            polylines[0].StrokeThickness.Should().Be(5);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ImportedAdditionalTrendlineUsesItsOwnStroke()
    {
        await Session.Dispatch(() =>
        {
            const string extra = """<c:trendline xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"><c:trendlineType val="linear"/><c:spPr><a:ln xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" w="50800"><a:solidFill><a:srgbClr val="123456"/></a:solidFill></a:ln></c:spPr></c:trendline>""";
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false, ShowLinearTrendline = true,
                SeriesTrendlines = [new ChartSeriesTrendline { SeriesIndex = 0, Thickness = 2 }],
                AdditionalSeriesTrendlinesXml = [new ChartSeriesRawXmlEntry(0, extra)]
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(BuildRequest(chart)), 300, 200);
            var lines = canvas.Children.OfType<Polyline>().ToList();
            lines.Should().HaveCount(2);
            lines[1].StrokeThickness.Should().Be(4);
            ((ISolidColorBrush)lines[1].Stroke!).Color.Should().Be(Color.FromRgb(0x12, 0x34, 0x56));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task TrendlineLabels_UseEachSeriesFormattingAndManualPosition()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                ShowLegend = false,
                ShowLinearTrendline = true,
                SeriesTrendlines =
                [
                    new ChartSeriesTrendline
                    {
                        SeriesIndex = 0, ShowEquation = true, LabelFontSize = 18,
                        LabelTextColor = new CellColor(12, 34, 56),
                        LabelFillColor = new CellColor(210, 220, 230),
                        LabelBorderColor = new CellColor(70, 80, 90), LabelBorderThickness = 3,
                        LabelLayout = new ChartManualLayoutModel { XMode = "edge", YMode = "edge", X = 0.2, Y = 0.3 },
                    },
                    new ChartSeriesTrendline { SeriesIndex = 1, ShowEquation = true, LabelAngle = 45 },
                ],
            };

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(BuildRequest(chart)), 300, 200);

            var label = canvas.Children.OfType<TextBlock>().Single(t => t.Text?.StartsWith("y = ") == true);
            label.FontSize.Should().Be(18);
            ((ISolidColorBrush)label.Foreground!).Color.Should().Be(Color.FromRgb(12, 34, 56));
            Canvas.GetLeft(label).Should().Be(64);
            Canvas.GetTop(label).Should().Be(64);
            canvas.Children.OfType<Rectangle>().Any(r =>
                r.StrokeThickness == 3 && r.Fill is ISolidColorBrush fill &&
                fill.Color == Color.FromRgb(210, 220, 230) &&
                r.Stroke is ISolidColorBrush stroke && stroke.Color == Color.FromRgb(70, 80, 90)).Should().BeTrue();
            canvas.Children.OfType<Canvas>().Any(c =>
                c.RenderTransform is RotateTransform rotation && rotation.Angle == 45 &&
                c.Children.OfType<TextBlock>().Any(t => t.Text != null && t.Text.StartsWith("y = "))).Should().BeTrue();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Trendline_chartWideFlag_stillDrawsOnEverySeries()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Column, ShowLegend = false, ShowLinearTrendline = true };

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(BuildRequest(chart)), 300, 200);

            canvas.Children.OfType<Polyline>().Should().HaveCount(3);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ErrorBars_areDrawnOnlyForTheirSeries_withTheirOwnThickness()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                ShowLegend = false,
                ShowErrorBars = true,
                SeriesErrorBars =
                [
                    new ChartSeriesErrorBars { SeriesIndex = 2, Kind = ChartErrorBarKind.FixedValue, Value = 1, Direction = ChartErrorBarDirection.Plus, Thickness = 3, EndCaps = false },
                ],
            };

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(BuildRequest(chart)), 300, 200);

            // One whisker line per point of series 2 only (end caps off), all with series 2's thickness.
            var lines = canvas.Children.OfType<Line>().Where(l => l.StrokeThickness == 3).ToList();
            lines.Should().HaveCount(4);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Scatter_rendersBothErrorBarDirections()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Scatter, ShowLegend = false, ShowErrorBars = true,
                SeriesErrorBars = [new ChartSeriesErrorBars
                {
                    SeriesIndex = 0, AxisDirection = ChartErrorBarAxisDirection.X,
                    Kind = ChartErrorBarKind.FixedValue, Value = 1, Thickness = 3, EndCaps = false
                }],
                AdditionalSeriesErrorBarsXml = [new ChartSeriesRawXmlEntry(0,
                    """
                    <errBars xmlns="http://schemas.openxmlformats.org/drawingml/2006/chart">
                      <errDir val="y"/><errBarType val="both"/><errValType val="fixedVal"/><val val="2"/>
                      <spPr xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><a:ln w="63500"/></spPr>
                    </errBars>
                    """)]
            };
            var layout = ChartLayoutEngine.Layout(BuildRequest(chart));
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
            canvas.Children.OfType<Line>().Count(line => line.StrokeThickness == 3).Should().Be(8);
            canvas.Children.OfType<Line>().Count(line => line.StrokeThickness == 5).Should().Be(16, "each vertical whisker has two end caps");
            layout.Series[0].AdditionalErrorBars.Should().ContainSingle();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ErrorBar_endCaps_useWpfPerpendicularCategoryAxisOffset()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                ShowLegend = false,
                ShowErrorBars = true,
                SeriesErrorBars =
                [
                    new ChartSeriesErrorBars
                    {
                        SeriesIndex = 2,
                        Kind = ChartErrorBarKind.FixedValue,
                        Value = 1,
                        Direction = ChartErrorBarDirection.Both,
                        EndCaps = true,
                    },
                ],
            };
            var layout = ChartLayoutEngine.Layout(BuildRequest(chart));
            var whisker = layout.Series.Single(series => series.SeriesIndex == 2).ErrorBars!
                .Whiskers[0];
            var categoryScale = layout.CategoryAxis!.Scale;
            var expectedHalfWidth = Math.Abs(categoryScale.Transform(0.08) - categoryScale.Transform(0));

            (whisker.PlusCapEnd.X - whisker.PlusCapStart.X).Should().BeApproximately(expectedHalfWidth * 2, 1e-8);
            (whisker.MinusCapEnd.X - whisker.MinusCapStart.X).Should().BeApproximately(expectedHalfWidth * 2, 1e-8);
            whisker.PlusCapStart.Y.Should().Be(whisker.PlusEnd.Y);
            whisker.PlusCapEnd.Y.Should().Be(whisker.PlusEnd.Y);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Renderer_paintsErrorBarCapsAtThePerpendicularCategoryScaleWidth()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                ShowLegend = false,
                ShowErrorBars = true,
                SeriesErrorBars =
                [
                    new ChartSeriesErrorBars
                    {
                        SeriesIndex = 2,
                        Kind = ChartErrorBarKind.FixedValue,
                        Value = 1,
                        Direction = ChartErrorBarDirection.Both,
                        EndCaps = true,
                        Color = new CellColor(240, 10, 140),
                    },
                ],
            };
            var request = BuildRequest(chart);
            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
            var caps = canvas.Children.OfType<Line>()
                .Where(line => line.Stroke is ISolidColorBrush brush &&
                               brush.Color == Color.FromRgb(240, 10, 140) &&
                               Math.Abs(line.StartPoint.Y - line.EndPoint.Y) < 1e-8 &&
                               Math.Abs(line.StartPoint.X - line.EndPoint.X) > 1e-8)
                .ToArray();
            var categoryScale = layout.CategoryAxis!.Scale;
            var expectedWidth = Math.Abs(categoryScale.Transform(0.08) - categoryScale.Transform(0)) * 2;

            caps.Should().HaveCount(8, "four data points each have plus and minus cap lines");
            caps.Should().OnlyContain(line =>
                Math.Abs(Math.Abs(line.EndPoint.X - line.StartPoint.X) - expectedWidth) < 1e-8);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ErrorBar_endCaps_preserveNonlinearPerpendicularAxisTransform()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Scatter,
                ShowLegend = false,
                YAxisLogScale = true,
                ShowErrorBars = true,
                SeriesErrorBars =
                [
                    new ChartSeriesErrorBars
                    {
                        SeriesIndex = 2,
                        Kind = ChartErrorBarKind.FixedValue,
                        Value = 1,
                        AxisDirection = ChartErrorBarAxisDirection.X,
                        Direction = ChartErrorBarDirection.Plus,
                        EndCaps = true,
                    },
                ],
            };
            var layout = ChartLayoutEngine.Layout(BuildRequest(chart));
            var whisker = layout.Series.Single(series => series.SeriesIndex == 2).ErrorBars!
                .Whiskers[0];
            var perpendicularScale = layout.ValueAxis!.Scale;
            const double perpendicularValue = 2;

            (whisker.PlusCapStart.Y - whisker.PlusEnd.Y).Should().BeApproximately(
                perpendicularScale.Transform(perpendicularValue - 0.08) - perpendicularScale.Transform(perpendicularValue),
                1e-8);
            (whisker.PlusCapEnd.Y - whisker.PlusEnd.Y).Should().BeApproximately(
                perpendicularScale.Transform(perpendicularValue + 0.08) - perpendicularScale.Transform(perpendicularValue),
                1e-8);
            Math.Abs(whisker.PlusCapStart.Y - whisker.PlusEnd.Y)
                .Should().NotBeApproximately(
                    Math.Abs(whisker.PlusCapEnd.Y - whisker.PlusEnd.Y),
                    1e-8,
                    "logarithmic scale spacing is asymmetric around the anchor");
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(ChartType.Bar, ChartErrorBarAxisDirection.X, false)]
    [InlineData(ChartType.Scatter, ChartErrorBarAxisDirection.X, false)]
    [InlineData(ChartType.Scatter, ChartErrorBarAxisDirection.Y, true)]
    public async Task ErrorBar_endCaps_useThePerpendicularAxisScale(
        ChartType type,
        ChartErrorBarAxisDirection direction,
        bool perpendicularAxisIsX)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = type,
                ShowLegend = false,
                ShowErrorBars = true,
                SeriesErrorBars =
                [
                    new ChartSeriesErrorBars
                    {
                        SeriesIndex = 2,
                        Kind = ChartErrorBarKind.FixedValue,
                        Value = 1,
                        AxisDirection = direction,
                        Direction = ChartErrorBarDirection.Both,
                        EndCaps = true,
                    },
                ],
            };
            var layout = ChartLayoutEngine.Layout(BuildRequest(chart));
            var whisker = layout.Series.Single(series => series.SeriesIndex == 2).ErrorBars!
                .Whiskers[0];
            var perpendicularScale = type == ChartType.Bar || perpendicularAxisIsX
                ? layout.CategoryAxis!.Scale
                : layout.ValueAxis!.Scale;
            var perpendicularValue = type == ChartType.Scatter
                ? direction == ChartErrorBarAxisDirection.X ? 2d : 0d
                : 0d;
            var expectedHalfLength = Math.Abs(
                perpendicularScale.Transform(perpendicularValue + 0.08) -
                perpendicularScale.Transform(perpendicularValue));
            var actualFullLength = perpendicularAxisIsX
                ? whisker.PlusCapEnd.X - whisker.PlusCapStart.X
                : whisker.PlusCapEnd.Y - whisker.PlusCapStart.Y;

            Math.Abs(actualFullLength).Should().BeApproximately(expectedHalfLength * 2, 1e-8);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ColumnLegendKeys_UseThePlottedOutlineAndRespectNoLine()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                ShowLegend = true,
                LegendPosition = ChartLegendPosition.Right,
                SeriesFormats =
                [
                    new ChartSeriesFormat(SeriesIndex: 0, FillColor: new CellColor(20, 40, 60),
                        StrokeColor: new CellColor(90, 110, 130), StrokeThickness: 3, StrokeAlpha: 0.5),
                    new ChartSeriesFormat(SeriesIndex: 1, NoLine: true)
                ]
            };
            var layout = ChartLayoutEngine.Layout(BuildRequest(chart));
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
            Rectangle Key(int index)
            {
                var bounds = layout.Legend.Entries.Single(entry => entry.SeriesIndex == index).SwatchRect;
                return canvas.Children.OfType<Rectangle>().Single(rect =>
                    Math.Abs(Canvas.GetLeft(rect) - bounds.Left) < 0.01 &&
                    Math.Abs(Canvas.GetTop(rect) - bounds.Top) < 0.01);
            }

            var outlined = Key(0);
            ((ISolidColorBrush)outlined.Stroke!).Color.Should().Be(Color.FromArgb(128, 90, 110, 130));
            outlined.StrokeThickness.Should().Be(3);
            Key(1).Stroke.Should().BeNull();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Legend_listsTrendlineRowsWithExcelNamesAndALineSwatch()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                ShowLegend = true,
                LegendPosition = ChartLegendPosition.Right,
                ShowLinearTrendline = true,
                SeriesTrendlines = [new ChartSeriesTrendline { SeriesIndex = 1 }],
            };

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(BuildRequest(chart)), 300, 200);

            canvas.Children.OfType<TextBlock>().Select(t => t.Text).Should().Contain("Linear (S1)");
        }, CancellationToken.None);
    }
}
