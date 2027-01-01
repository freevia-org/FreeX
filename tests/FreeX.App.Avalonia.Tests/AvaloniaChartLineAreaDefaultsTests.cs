using System.IO.Compression;
using System.Xml.Linq;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;

using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.Core.Model;
using FreeX.Core.IO;
using FreeX.Core.Commands;
using FreeX.App.Services;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Headless-render regression tests for two Avalonia Line/Area chart parity fixes with WPF/Excel
/// (findings G34, G38):
/// <list type="bullet">
///   <item>G34 — Line and Area series with no explicit <see cref="ChartSeriesFormat.MarkerStyle"/>
///     override must draw no point markers, matching WPF's OxyPlot default (MarkerType.None) and
///     Excel's plain Line/Area charts. Markers should only appear when explicitly requested.</item>
///   <item>G38 — an Area series with no explicit <see cref="ChartSeriesFormat.StrokeThickness"/>
///     override must use the same default stroke weight as Line/Radar (2px), matching WPF's OxyPlot
///     AreaSeries default, instead of a hardcoded 1px.</item>
/// </list>
/// Uses the Avalonia headless platform (via the shared <see cref="RibbonHeadlessApp"/> session)
/// because Polyline/Polygon/Ellipse need <c>IPlatformRenderInterface</c> to render/measure.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartLineAreaDefaultsTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    private static ChartLayoutRequest BuildRequest(ChartModel chart, IReadOnlyList<string> categories, IReadOnlyList<ChartSeriesData> series) =>
        new()
        {
            Chart = chart,
            Categories = categories,
            Series = series,
            PlotArea = new PlotRect(0, 0, 300, 200),
            TextMeasurer = new AvaloniaTextMeasurer(),
        };

    private static ChartSeriesData Series(int index, string? name, params double?[] values) =>
        new() { SeriesIndex = index, Name = name, Values = values };

    [Fact]
    public async Task SeriesColorEdit_RendersFillAndStrokeAfterNoPaint()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Area,
                ShowLegend = false,
                SeriesFormats = [new ChartSeriesFormat(0, NoFill: true, NoLine: true)],
            };
            var original = ChartSeriesFormatPlanner.Read(chart, 0);
            var options = ChartSeriesFormatPlanner.PlanEdits(chart,
                [new(original, original with { FillColor = new CellColor(210, 30, 50), StrokeColor = new CellColor(20, 80, 140) })]);
            chart.SeriesFormats = options.SeriesFormats!.ToList();
            var request = BuildRequest(chart, ["A", "B", "C"], [Series(0, "S1", 1, 2, 3)]);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 300, 200);
            var area = canvas.Children.OfType<Polygon>().Should().ContainSingle().Subject;
            ((global::Avalonia.Media.ISolidColorBrush)area.Fill!).Color
                .Should().Be(global::Avalonia.Media.Color.FromArgb(0x64, 210, 30, 50));
            ((global::Avalonia.Media.ISolidColorBrush)area.Stroke!).Color
                .Should().Be(global::Avalonia.Media.Color.FromRgb(20, 80, 140));
        }, CancellationToken.None);
    }

    // ── G34: no markers by default ───────────────────────────────────────────

    [Fact]
    public async Task G34_Line_series_without_explicit_MarkerStyle_draws_no_markers()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Line,
                ShowLegend = false,
            };
            var request = BuildRequest(chart, ["A", "B", "C"], [Series(0, "S1", 1, 2, 3)]);
            var layout = ChartLayoutEngine.Layout(request);

            var renderer = new AvaloniaChartRenderer(chart, WorkbookTheme.Office);
            var canvas = renderer.Render(layout, 300, 200);

            canvas.Children.OfType<Ellipse>().Should().BeEmpty(
                "G34: a Line series with no explicit MarkerStyle override must not draw circle markers, matching WPF/Excel");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task G34_Line_series_with_explicit_MarkerStyle_still_draws_markers()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Line,
                ShowLegend = false,
                SeriesFormats = [new ChartSeriesFormat(SeriesIndex: 0, MarkerStyle: ChartMarkerStyle.Circle)],
            };
            var request = BuildRequest(chart, ["A", "B", "C"], [Series(0, "S1", 1, 2, 3)]);
            var layout = ChartLayoutEngine.Layout(request);

            var renderer = new AvaloniaChartRenderer(chart, WorkbookTheme.Office);
            var canvas = renderer.Render(layout, 300, 200);

            canvas.Children.OfType<Ellipse>().Should().NotBeEmpty(
                "an explicit MarkerStyle override must still draw markers");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task G34_Area_series_without_explicit_MarkerStyle_draws_no_markers()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Area,
                ShowLegend = false,
            };
            var request = BuildRequest(chart, ["A", "B", "C"], [Series(0, "S1", 1, 2, 3)]);
            var layout = ChartLayoutEngine.Layout(request);

            var renderer = new AvaloniaChartRenderer(chart, WorkbookTheme.Office);
            var canvas = renderer.Render(layout, 300, 200);

            canvas.Children.OfType<Ellipse>().Should().BeEmpty(
                "G34: an Area series with no explicit MarkerStyle override must not draw circle markers, matching WPF/Excel");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MarkerBorders_UseSeriesAndPointOverridesBeforeLineStyle()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Line, ShowLegend = false,
                SeriesFormats = [new ChartSeriesFormat(0, StrokeColor: new CellColor(10, 20, 30),
                    StrokeThickness: 2, MarkerStyle: ChartMarkerStyle.Circle,
                    MarkerBorderColor: new CellColor(200, 30, 40), MarkerBorderThickness: 4)],
                PointMarkerFormats = [new ChartPointMarkerFormat(0, 0,
                    BorderColor: new CellColor(30, 200, 40), BorderThickness: 6)]
            };
            var request = BuildRequest(chart, ["A", "B", "C"], [Series(0, "S1", 1, 2, 3)]);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 300, 200);
            var markers = canvas.Children.OfType<Ellipse>().OrderBy(Canvas.GetLeft).ToArray();
            markers.Should().HaveCount(3);
            ((global::Avalonia.Media.ISolidColorBrush)markers[0].Stroke!).Color
                .Should().Be(global::Avalonia.Media.Color.FromRgb(30, 200, 40));
            markers[0].StrokeThickness.Should().Be(6);
            ((global::Avalonia.Media.ISolidColorBrush)markers[1].Stroke!).Color
                .Should().Be(global::Avalonia.Media.Color.FromRgb(200, 30, 40));
            markers[1].StrokeThickness.Should().Be(4);
            var line = canvas.Children.OfType<Polyline>().Single();
            ((global::Avalonia.Media.ISolidColorBrush)line.Stroke!).Color
                .Should().Be(global::Avalonia.Media.Color.FromRgb(10, 20, 30));
            line.StrokeThickness.Should().Be(2);

            chart.ShowLegend = true;
            var layout = ChartLayoutEngine.Layout(request);
            var legend = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
            layout.Legend.Position.Should().Be(ChartLegendPosition.Right);
            layout.Legend.Entries.Single().HideSwatch.Should().BeFalse();
            layout.Legend.Entries.Single().IsTrendline.Should().BeFalse();
            layout.Legend.Entries.Single().SeriesIndex.Should().Be(0);
            ChartStylePlanner.ResolveMarkerBorderColor(chart.SeriesFormats.Single(), WorkbookTheme.Office)
                .Should().Be(new CellColor(200, 30, 40));
            var swatch = layout.Legend.Entries.Single().SwatchRect;
            var legendMarker = legend.Children.OfType<Ellipse>().Single(marker =>
                Math.Abs(Canvas.GetLeft(marker) + marker.Width / 2 - (swatch.Left + swatch.Width / 2)) < 0.01 &&
                Math.Abs(Canvas.GetTop(marker) + marker.Height / 2 - (swatch.Top + swatch.Height / 2)) < 0.01);
            ((global::Avalonia.Media.ISolidColorBrush)legendMarker.Stroke!).Color
                .Should().Be(global::Avalonia.Media.Color.FromRgb(200, 30, 40));
            legendMarker.StrokeThickness.Should().Be(4);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(ChartType.Area)]
    [InlineData(ChartType.StackedArea)]
    [InlineData(ChartType.PercentStackedArea)]
    public async Task AreaSeries_RespectNoFillNoLineAndDash(ChartType type)
    {
        await Session.Dispatch(() =>
        {
            Canvas Render(ChartSeriesFormat format)
            {
                var chart = new ChartModel { Type = type, ShowLegend = false, SeriesFormats = [format] };
                var request = BuildRequest(chart, ["A", "B", "C"], [Series(0, "S1", 1, 2, 3)]);
                return new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                    .Render(ChartLayoutEngine.Layout(request), 300, 200);
            }

            var noFill = Render(new ChartSeriesFormat(0, NoFill: true, DashStyle: ChartLineDashStyle.Dash))
                .Children.OfType<Polygon>().Should().ContainSingle().Subject;
            ((global::Avalonia.Media.ISolidColorBrush)noFill.Fill!).Color.A.Should().Be(0);
            noFill.Stroke.Should().NotBeNull();
            noFill.StrokeDashArray.Should().NotBeNull();

            var noLine = Render(new ChartSeriesFormat(0, NoLine: true))
                .Children.OfType<Polygon>().Should().ContainSingle().Subject;
            noLine.Stroke.Should().BeNull();
            ((global::Avalonia.Media.ISolidColorBrush)noLine.Fill!).Color.A.Should().BeGreaterThan(0);
        }, CancellationToken.None);
    }

    // ── G38: Area default stroke thickness matches Line/Radar (2px) ─────────

    [Fact]
    public async Task G38_Area_series_without_explicit_StrokeThickness_falls_back_to_two()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Area,
                ShowLegend = false,
            };
            var request = BuildRequest(chart, ["A", "B", "C"], [Series(0, "S1", 1, 2, 3)]);
            var layout = ChartLayoutEngine.Layout(request);

            var renderer = new AvaloniaChartRenderer(chart, WorkbookTheme.Office);
            var canvas = renderer.Render(layout, 300, 200);

            var polygon = canvas.Children.OfType<Polygon>().Should().ContainSingle(
                "G38: the area series must draw exactly one filled polygon").Subject;
            polygon.StrokeThickness.Should().Be(2.0,
                "G38: with no explicit series StrokeThickness the Area renderer must fall back to 2px, matching WPF's OxyPlot AreaSeries default");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task G38_Area_series_with_custom_StrokeThickness_uses_it_instead_of_default()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Area,
                ShowLegend = false,
                SeriesFormats = [new ChartSeriesFormat(SeriesIndex: 0, StrokeThickness: 5.0)],
            };
            var request = BuildRequest(chart, ["A", "B", "C"], [Series(0, "S1", 1, 2, 3)]);
            var layout = ChartLayoutEngine.Layout(request);

            var renderer = new AvaloniaChartRenderer(chart, WorkbookTheme.Office);
            var canvas = renderer.Render(layout, 300, 200);

            var polygon = canvas.Children.OfType<Polygon>().Should().ContainSingle().Subject;
            polygon.StrokeThickness.Should().Be(5.0,
                "an explicit series StrokeThickness override must be honored for Area series");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Line_gap_splits_the_stroke_and_does_not_draw_a_marker_for_the_empty_cell()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Line,
                ShowLegend = false,
                SeriesFormats = [new ChartSeriesFormat(SeriesIndex: 0, MarkerStyle: ChartMarkerStyle.Circle)],
            };
            var request = BuildRequest(chart, ["A", "B", "C", "D", "E"],
                [Series(0, "S1", 1, 2, null, 4, 5)]);
            var layout = ChartLayoutEngine.Layout(request);

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
            var segments = canvas.Children.OfType<Polyline>().ToList();

            segments.Should().HaveCount(2, "the empty category must break the line into two finite strokes");
            segments.Select(segment => segment.Points.Count).Should().Equal(2, 2);
            segments.SelectMany(segment => segment.Points).Should().OnlyContain(point =>
                double.IsFinite(point.X) && double.IsFinite(point.Y));
            canvas.Children.OfType<Ellipse>().Should().HaveCount(4,
                "the four populated cells have markers, while the blank cell has none");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Area_gap_keeps_each_finite_filled_run_and_leaves_the_empty_category_open()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Area, ShowLegend = false };
            var request = BuildRequest(chart, ["A", "B", "C", "D", "E"],
                [Series(0, "S1", 1, 2, null, 4, 5)]);
            var layout = ChartLayoutEngine.Layout(request);

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
            var areas = canvas.Children.OfType<Polygon>().ToList();

            areas.Should().HaveCount(2, "the blank category separates the two filled runs");
            areas.Select(area => area.Points.Count).Should().Equal(4, 4);
            areas.SelectMany(area => area.Points).Should().OnlyContain(point =>
                double.IsFinite(point.X) && double.IsFinite(point.Y));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Smooth_line_gap_splits_the_sampled_curve_into_finite_strokes()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Line,
                ShowLegend = false,
                SeriesFormats = [new ChartSeriesFormat(SeriesIndex: 0, Smooth: true)],
            };
            var request = BuildRequest(chart, ["A", "B", "C", "D", "E", "F", "G"],
                [Series(0, "S1", 1, 2, 1, null, 3, 5, 4)]);
            var layout = ChartLayoutEngine.Layout(request);

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
            var segments = canvas.Children.OfType<Polyline>().ToList();

            segments.Should().HaveCount(2, "the sampled curve must preserve the blank-cell break");
            segments.Should().OnlyContain(segment => segment.Points.Count > 3,
                "both three-point runs should retain their smooth interpolated geometry");
            segments.SelectMany(segment => segment.Points).Should().OnlyContain(point =>
                double.IsFinite(point.X) && double.IsFinite(point.Y));
        }, CancellationToken.None);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MinorGridlinesAreIndependentOfMinorTickMarks(bool showGridlines)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false,
                YAxisMinimum = 0, YAxisMaximum = 20, YAxisMajorUnit = 10, YAxisMinorUnit = 5,
                YAxisMinorTickStyle = ChartAxisTickStyle.Inside,
                ShowYAxisMinorGridlines = showGridlines,
                YAxisMinorGridlineColor = new CellColor(200, 30, 40),
                YAxisGridlineThickness = 2,
                YAxisMinorGridlineThickness = 4,
            };
            var request = BuildRequest(chart, ["A", "B"], [Series(0, "S1", 5, 15)]);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 300, 200);
            var lines = canvas.Children.OfType<Line>().ToArray();
            lines.Any(line => line.Stroke is global::Avalonia.Media.ISolidColorBrush brush &&
                brush.Color == global::Avalonia.Media.Color.FromRgb(200, 30, 40))
                .Should().Be(showGridlines);
            lines.Where(line => line.Stroke is global::Avalonia.Media.ISolidColorBrush brush &&
                brush.Color == global::Avalonia.Media.Color.FromRgb(200, 30, 40))
                .Should().OnlyContain(line => line.StrokeThickness == 4);
            lines.Should().Contain(line =>
                Math.Abs(Math.Abs(line.EndPoint.X - line.StartPoint.X) - 2.4) < 0.01 &&
                Math.Abs(line.EndPoint.Y - line.StartPoint.Y) < 0.01,
                "minor tick marks remain visible independently of gridlines");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ImportedNoFillGridlinesRemainHidden()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Hidden gridlines");
            var sheet = workbook.AddSheet("Data");
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("B"));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
            sheet.Charts.Add(new ChartModel
            {
                Type = ChartType.Column,
                DataRange = GridRange.Parse("A1:B3", sheet.Id),
                ShowXAxisMajorGridlines = true,
                ShowYAxisMajorGridlines = true,
                ShowYAxisMinorGridlines = true
            });

            using var stream = new MemoryStream();
            new XlsxFileAdapter().Save(workbook, stream);
            stream.Position = 0;
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
            {
                var entry = zip.GetEntry("xl/charts/chart1.xml")!;
                XDocument xml;
                using (var input = entry.Open())
                    xml = XDocument.Load(input);
                XNamespace chartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";
                XNamespace drawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";
                var valueAxis = xml.Descendants(chartNs + "valAx").Single();
                foreach (var gridline in new[] { "majorGridlines", "minorGridlines" })
                {
                    var line = valueAxis.Element(chartNs + gridline)!.Element(chartNs + "spPr")!
                        .Element(drawingNs + "ln")!;
                    line.RemoveNodes();
                    line.Add(new XElement(drawingNs + "noFill"));
                }
                entry.Delete();
                using var output = zip.CreateEntry("xl/charts/chart1.xml").Open();
                xml.Save(output);
            }

            stream.Position = 0;
            var loadedWorkbook = new XlsxFileAdapter().Load(stream);
            var chart = loadedWorkbook.GetSheetAt(0).Charts.Single();
            chart.ShowXAxisMajorGridlines.Should().BeTrue();
            chart.ShowYAxisMajorGridlines.Should().BeFalse();
            chart.ShowYAxisMinorGridlines.Should().BeFalse();
            var layout = ChartLayoutEngine.Layout(BuildRequest(chart, ["A", "B"], [Series(0, "Value", 10, 20)]));
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
            var horizontalGridlines = canvas.Children.OfType<Line>().Where(line =>
                Math.Abs(line.EndPoint.Y - line.StartPoint.Y) < 0.01 &&
                line.Stroke is global::Avalonia.Media.ISolidColorBrush brush &&
                (brush.Color == global::Avalonia.Media.Color.FromRgb(220, 220, 220) ||
                 brush.Color == global::Avalonia.Media.Color.FromRgb(235, 235, 235)));
            horizontalGridlines.Should().BeEmpty();

            using var saved = new MemoryStream();
            new XlsxFileAdapter().Save(loadedWorkbook, saved);
            saved.Position = 0;
            var reloaded = new XlsxFileAdapter().Load(saved).GetSheetAt(0).Charts.Single();
            reloaded.ShowYAxisMajorGridlines.Should().BeFalse();
            reloaded.ShowYAxisMinorGridlines.Should().BeFalse();
            reloaded.ShowXAxisMajorGridlines.Should().BeTrue();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SuppressedAxisLineSurvivesXlsxAndCanBeRestoredByUndo()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Axis line");
            var sheet = workbook.AddSheet("Data");
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
            sheet.Charts.Add(new ChartModel
            {
                Type = ChartType.Column,
                DataRange = GridRange.Parse("A1:B2", sheet.Id),
                XAxisLineSuppressed = true,
                XAxisMajorTickStyle = ChartAxisTickStyle.None,
                YAxisMajorTickStyle = ChartAxisTickStyle.None
            });
            using var stream = new MemoryStream();
            new XlsxFileAdapter().Save(workbook, stream);
            stream.Position = 0;
            var loaded = new XlsxFileAdapter().Load(stream);
            var loadedSheet = loaded.GetSheetAt(0);
            var chart = loadedSheet.Charts.Single();
            chart.XAxisLineSuppressed.Should().BeTrue();
            chart.YAxisLineSuppressed.Should().BeFalse();

            bool HasAxisRule()
            {
                var layout = ChartLayoutEngine.Layout(BuildRequest(chart, ["A", "B"], [Series(0, "Value", 10, 20)]));
                var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 200);
                return canvas.Children.OfType<Line>().Any(line =>
                    line.Stroke is global::Avalonia.Media.ISolidColorBrush brush &&
                    brush.Color == global::Avalonia.Media.Color.FromRgb(217, 217, 217));
            }

            HasAxisRule().Should().BeFalse();
            var context = new WorkbookCommandContext(loaded);
            var command = new SetChartLayoutCommand(loadedSheet.Id, chart.Id,
                new ChartLayoutOptions(XAxisLineColor: new CellColor(217, 217, 217)));
            command.Apply(context).Success.Should().BeTrue();
            chart.XAxisLineSuppressed.Should().BeFalse();
            HasAxisRule().Should().BeTrue();
            command.Revert(context);
            chart.XAxisLineSuppressed.Should().BeTrue();
            HasAxisRule().Should().BeFalse();
        }, CancellationToken.None);
    }

}
