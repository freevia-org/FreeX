using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;

using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Pins two layout defects found by rendering the Avalonia host offscreen: a chart title dragged onto
/// the plot area vanished behind the plot background and series, and an existing threaded-comment
/// card (conversation, reply editor, resolve toggle, thread actions, Save/Cancel) spilled below its
/// fixed-height card background with its bottom buttons unreachable.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartTitleAndCommentCardLayoutTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task LinkedAxisTitle_RendersCurrentWorksheetText()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Linked axis");
            var sheet = workbook.AddSheet("Data");
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Current axis"));
            var chart = new ChartModel
            {
                Type = ChartType.Column, DataRange = GridRange.Parse("A1:A2", sheet.Id),
                XAxisTitle = "Cached axis", XAxisTitleVerbatimXml = """
                    <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
                      <c:tx><c:strRef><c:f>Data!$B$1</c:f></c:strRef></c:tx>
                    </c:title>
                    """
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A", "B"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] }],
                PlotArea = new PlotRect(40, 20, 240, 150), TextMeasurer = new AvaloniaTextMeasurer()
            };
            request = LiveChartRangeDataLabelResolver.Apply(workbook, request, sheet.Id);
            var visual = AvaloniaChartVisualFactory.Render(chart, request, WorkbookTheme.Office, 360, 240);
            Assert.Contains(visual.Canvas.Children.OfType<TextBlock>(), title => title.Text == "Current axis");
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LinkedAxisTitle_RendersCurrentTextWithAuthoredStyle()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Linked axis style");
            var sheet = workbook.AddSheet("Data");
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Current axis"));
            var chart = new ChartModel
            {
                Type = ChartType.Column, DataRange = GridRange.Parse("A1:A2", sheet.Id),
                XAxisTitle = "Cached axis", XAxisTitleVerbatimXml = """
                    <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                             xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                      <c:tx><c:strRef><c:f>Data!$B$1</c:f></c:strRef></c:tx>
                      <c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr b="1" i="1">
                        <a:solidFill><a:srgbClr val="D21428"/></a:solidFill>
                      </a:defRPr></a:pPr><a:endParaRPr/></a:p></c:txPr>
                    </c:title>
                    """
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A", "B"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] }],
                PlotArea = new PlotRect(40, 20, 240, 150), TextMeasurer = new AvaloniaTextMeasurer()
            };
            request = LiveChartRangeDataLabelResolver.Apply(workbook, request, sheet.Id);
            var visual = AvaloniaChartVisualFactory.Render(chart, request, WorkbookTheme.Office, 360, 240);
            var title = visual.Canvas.Children.OfType<TextBlock>().Single(block =>
                block.Inlines?.OfType<global::Avalonia.Controls.Documents.Run>().Any(run => run.Text == "Current axis") == true);
            var run = title.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().Single();
            Assert.Equal(FontWeight.Bold, run.FontWeight);
            Assert.Equal(FontStyle.Italic, run.FontStyle);
            Assert.Equal(Color.FromRgb(210, 20, 40), ((ISolidColorBrush)run.Foreground!).Color);
            Assert.Equal("Cached axis", chart.XAxisTitle);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LinkedChartTitle_RendersCurrentWorksheetText()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Linked title");
            var sheet = workbook.AddSheet("Data");
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Current title"));
            var chart = new ChartModel
            {
                Type = ChartType.Column, DataRange = GridRange.Parse("A1:A2", sheet.Id),
                Title = "Cached title", TitleFormula = "Data!$B$1"
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A", "B"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] }],
                PlotArea = new PlotRect(40, 20, 240, 150), TextMeasurer = new AvaloniaTextMeasurer()
            };
            request = LiveChartRangeDataLabelResolver.Apply(workbook, request, sheet.Id);
            var visual = AvaloniaChartVisualFactory.Render(chart, request, WorkbookTheme.Office, 360, 240);
            Assert.Contains(visual.Canvas.Children.OfType<TextBlock>(), title => title.Text == "Current title");
            Assert.Equal("Cached title", chart.Title);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NativeReload_RendersSecondaryAxisTitleAndDisplayUnits()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Axis formatting");
            var sheet = workbook.AddSheet("Data");
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                DataRange = GridRange.Parse("A1:C3", sheet.Id),
                ShowSecondaryAxis = true,
                SecondaryAxisSeriesIndexes = [1],
                SecondaryAxisTitle = "Growth",
                SecondaryAxisTitleFontSize = 17,
                SecondaryAxisTitleRotation = 30 * 60000,
                SecondaryAxisDisplayUnit = ChartAxisDisplayUnit.Millions,
                ShowSecondaryAxisDisplayUnitLabel = true
            };
            sheet.Charts.Add(chart);
            using var stream = new MemoryStream();
            var adapter = new FreeX.Core.IO.NativeJsonAdapter();
            adapter.Save(workbook, stream);
            stream.Position = 0;
            var loaded = adapter.Load(stream).GetSheetAt(0).Charts.Single();
            var request = new ChartLayoutRequest
            {
                Chart = loaded,
                Categories = ["A", "B"],
                Series =
                [
                    new ChartSeriesData { SeriesIndex = 0, Name = "Sales", Values = [10, 20] },
                    new ChartSeriesData { SeriesIndex = 1, Name = "Growth", Values = [2_000_000, 4_000_000] }
                ],
                PlotArea = new PlotRect(40, 20, 240, 150),
                TextMeasurer = new AvaloniaTextMeasurer()
            };
            var canvas = new AvaloniaChartRenderer(loaded, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 360, 240);
            var title = canvas.Children.OfType<TextBlock>().Single(text => text.Text == "Growth (Millions)");
            Assert.Equal(17, title.FontSize);
            Assert.Equal(30, Assert.IsType<RotateTransform>(title.RenderTransform).Angle);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ChartTitle_RendersExplicitWeightAndColor()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                Title = "Revenue",
                ChartTitleBold = false,
                ChartTitleTextColor = new CellColor(210, 20, 40)
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["A", "B"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] }],
                PlotArea = new PlotRect(40, 30, 240, 150),
                TextMeasurer = new AvaloniaTextMeasurer()
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 360, 240);
            var title = canvas.Children.OfType<TextBlock>().Single(item => item.Text == "Revenue");
            title.FontWeight.Should().Be(FontWeight.Normal);
            ((ISolidColorBrush)title.Foreground!).Color.Should().Be(Color.FromRgb(210, 20, 40));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LegendEntries_RenderTheirOwnTextFormatting()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                ShowLegend = true,
                LegendBold = true,
                LegendFontFamily = "+mn-lt",
                LegendEntries = [new ChartLegendEntryModel(1, null, false, true, 17, new CellColor(210, 20, 40), TextFontFamily: "Courier New")],
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["A", "B"],
                Series =
                [
                    new ChartSeriesData { SeriesIndex = 0, Name = "First", Values = [1, 2] },
                    new ChartSeriesData { SeriesIndex = 1, Name = "Second", Values = [2, 3] },
                ],
                PlotArea = new PlotRect(30, 20, 300, 180),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 380, 240);
            var first = canvas.Children.OfType<TextBlock>().Single(item => item.Text == "First");
            var second = canvas.Children.OfType<TextBlock>().Single(item => item.Text == "Second");
            first.FontFamily.Name.Should().Be(WorkbookTheme.Office.MinorFontName);
            second.FontFamily.Name.Should().Be("Courier New");
            first.FontWeight.Should().Be(FontWeight.Bold);
            second.FontWeight.Should().Be(FontWeight.Normal);
            second.FontStyle.Should().Be(FontStyle.Italic);
            second.FontSize.Should().Be(17);
            ((ISolidColorBrush)second.Foreground!).Color.Should().Be(Color.FromRgb(210, 20, 40));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task TrendlineLegend_UsesItsOwnTextFormatting()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Line,
                ShowLegend = true,
                ShowLinearTrendline = true,
                LegendEntries = [new ChartLegendEntryModel(2, null, TextBold: true, TextFontFamily: "Courier New")]
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["A", "B"],
                Series =
                [
                    new ChartSeriesData { SeriesIndex = 0, Name = "First", Values = [1, 2] },
                    new ChartSeriesData { SeriesIndex = 1, Name = "Second", Values = [2, 3] }
                ],
                PlotArea = new PlotRect(30, 20, 300, 180),
                TextMeasurer = new AvaloniaTextMeasurer()
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 380, 240);
            var firstTrend = canvas.Children.OfType<TextBlock>().Single(item => item.Text == "Linear (First)");
            var secondTrend = canvas.Children.OfType<TextBlock>().Single(item => item.Text == "Linear (Second)");
            firstTrend.FontFamily.Name.Should().Be("Courier New");
            firstTrend.FontWeight.Should().Be(FontWeight.Bold);
            secondTrend.FontWeight.Should().Be(FontWeight.Normal);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LongLegendLabels_StayInsideTheirAllocatedBounds()
    {
        await Session.Dispatch(() =>
        {
            var name = string.Concat(Enumerable.Repeat("A\u0301📈", 24));
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                ShowLegend = true,
                LegendPosition = ChartLegendPosition.Right,
                LegendBold = true,
                LegendItalic = true
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["A", "B"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = name, Values = [1, 2] }],
                PlotArea = new PlotRect(30, 20, 200, 150),
                TextMeasurer = new AvaloniaTextMeasurer()
            };
            var layout = ChartLayoutEngine.Layout(request);
            var entry = layout.Legend.Entries.Should().ContainSingle().Subject;
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 260, 200);
            var label = canvas.Children.OfType<TextBlock>().Single(item => item.Text == name);
            label.TextTrimming.Should().Be(TextTrimming.CharacterEllipsis);
            label.Width.Should().Be(entry.LabelRect.Width);
            label.ClipToBounds.Should().BeTrue();
            label.FontWeight.Should().Be(FontWeight.Bold);
            label.FontStyle.Should().Be(FontStyle.Italic);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task AxisTitles_RenderTheirIndividualSizesAndColors()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                XAxisTitle = "Period",
                YAxisTitle = "Revenue",
                XAxisTitleFontSize = 18,
                YAxisTitleFontSize = 9,
                XAxisTitleTextColor = new CellColor(210, 20, 40),
                YAxisTitleTextColor = new CellColor(20, 80, 210),
                XAxisTitleRotation = 2700000,
                YAxisTitleRotation = 0,
                ShowLegend = false,
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["A", "B"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "S", Values = [1, 2] }],
                PlotArea = new PlotRect(40, 20, 240, 150),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 320, 220);
            var x = canvas.Children.OfType<TextBlock>().Single(item => item.Text == "Period");
            var y = canvas.Children.OfType<TextBlock>().Single(item => item.Text == "Revenue");
            x.FontSize.Should().Be(18);
            y.FontSize.Should().Be(9);
            x.FontWeight.Should().Be(FontWeight.Normal);
            y.FontWeight.Should().Be(FontWeight.Normal);
            ((ISolidColorBrush)x.Foreground!).Color.Should().Be(Color.FromRgb(210, 20, 40));
            ((ISolidColorBrush)y.Foreground!).Color.Should().Be(Color.FromRgb(20, 80, 210));
            ((RotateTransform)x.RenderTransform!).Angle.Should().Be(45);
            ((RotateTransform)y.RenderTransform!).Angle.Should().Be(0);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManuallySizedAxisTitle_FitsItsRotatedBox(bool vertical)
    {
        await Session.Dispatch(() =>
        {
            var manual = new ChartManualLayoutModel
            {
                XMode = "edge", YMode = "edge", X = .2, Y = .3,
                Width = vertical ? .1 : .25, Height = vertical ? .3 : .12
            };
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false,
                XAxisTitle = vertical ? null : "Regional revenue",
                YAxisTitle = vertical ? "Regional revenue" : null,
                XAxisTitleFontSize = 24, YAxisTitleFontSize = 24,
                XAxisTitleLayout = vertical ? null : manual,
                YAxisTitleLayout = vertical ? manual : null
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A", "B"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "S", Values = [1, 2] }],
                PlotArea = new PlotRect(40, 20, 240, 150), TextMeasurer = new AvaloniaTextMeasurer()
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 320, 220);
            var title = canvas.Children.OfType<TextBlock>().Single(item => item.Text == "Regional revenue");
            title.FontSize.Should().BeLessThan(24);
            (Canvas.GetLeft(title) + title.DesiredSize.Width / 2).Should().BeApproximately(320 * (.2 + manual.Width!.Value / 2), .5);
            (Canvas.GetTop(title) + title.DesiredSize.Height / 2).Should().BeApproximately(220 * (.3 + manual.Height!.Value / 2), .5);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AxisDisplayUnitCaption_RespectsVisibility(bool showCaption)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                YAxisTitle = "Revenue",
                YAxisDisplayUnit = ChartAxisDisplayUnit.Millions,
                ShowYAxisDisplayUnitLabel = showCaption,
                ShowLegend = false,
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["A", "B"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "S", Values = [3_000_000, 6_000_000] }],
                PlotArea = new PlotRect(40, 20, 240, 150),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 320, 220);
            canvas.Children.OfType<TextBlock>().Count(item => item.Text == (showCaption ? "Revenue (Millions)" : "Revenue"))
                .Should().Be(1);
            canvas.Children.OfType<TextBlock>().Count(item => item.Text == (showCaption ? "Revenue" : "Revenue (Millions)"))
                .Should().Be(0);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ChartTitle_isDrawnAfterThePlotBackgroundAndSeries_soADraggedTitleStaysVisible()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                Title = "Regional sales",
                ShowLegend = false,
                TitleLayout = new ChartManualLayoutModel { XMode = "edge", YMode = "edge", X = 0.2, Y = 0.5 },
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["A", "B", "C", "D"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "S0", Values = [1, 2, 3, 4] }],
                PlotArea = new PlotRect(0, 0, 300, 200),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 300, 200);

            var title = canvas.Children.OfType<TextBlock>().Single(t => t.Text == "Regional sales");
            var titleIndex = canvas.Children.IndexOf(title);
            var lastShapeIndex = canvas.Children.Select((child, index) => (child, index))
                .Where(x => x.child is Rectangle or Polyline or Line)
                .Max(x => x.index);
            titleIndex.Should().BeGreaterThan(lastShapeIndex,
                "the title must paint on top of the plot background, gridlines and series");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ResizedLegend_RendersLabelsInsideItsManualBounds()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = true, LegendPosition = ChartLegendPosition.Right,
                LegendLayout = new ChartManualLayoutModel { XMode = "edge", YMode = "edge", X = .5, Y = .2, Width = .4, Height = .4 }
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["Q1", "Q2"],
                Series =
                [
                    new ChartSeriesData { SeriesIndex = 0, Name = "North", Values = [1, 2] },
                    new ChartSeriesData { SeriesIndex = 1, Name = "South", Values = [2, 3] },
                    new ChartSeriesData { SeriesIndex = 2, Name = "West", Values = [3, 4] }
                ],
                PlotArea = new PlotRect(40, 30, 320, 220), TextMeasurer = new AvaloniaTextMeasurer()
            }.WithChartSize(400, 300);
            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 400, 300);
            layout.Legend.Entries.Count.Should().BeGreaterThan(0);
            foreach (var entry in layout.Legend.Entries)
            {
                var label = canvas.Children.OfType<TextBlock>().Single(t => t.Text == entry.Label);
                Canvas.GetLeft(label).Should().BeInRange(layout.Legend.Bounds.Left, layout.Legend.Bounds.Right);
                Canvas.GetTop(label).Should().BeInRange(layout.Legend.Bounds.Top, layout.Legend.Bounds.Bottom);
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ManuallyPositionedTitle_UsesChartHeightInsteadOfTopPlotGutter()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, Title = "Sales", ChartTitleFontSize = 24, ShowLegend = false,
                TitleLayout = new ChartManualLayoutModel { YMode = "edge", Y = .5 }
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["Q1", "Q2"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Revenue", Values = [1, 2] }],
                PlotArea = new PlotRect(0, 8, 400, 200), TextMeasurer = new AvaloniaTextMeasurer()
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 400, 300);
            var title = canvas.Children.OfType<TextBlock>().Single(text => text.Text == chart.Title);
            title.FontSize.Should().Be(24);
            Canvas.GetTop(title).Should().BeApproximately(150, 0.1);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ManuallySizedTitle_FitsAndCentersTextInTheAuthoredBox()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, Title = "Regional revenue by quarter", ChartTitleFontSize = 24,
                ShowLegend = false,
                TitleLayout = new ChartManualLayoutModel
                {
                    XMode = "edge", YMode = "edge", X = .2, Y = .3,
                    Width = .3, Height = .2
                }
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["Q1", "Q2"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Revenue", Values = [1, 2] }],
                PlotArea = new PlotRect(0, 40, 400, 200), TextMeasurer = new AvaloniaTextMeasurer()
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 400, 300);
            var title = canvas.Children.OfType<TextBlock>().Single(text => text.Text == chart.Title);
            Canvas.GetLeft(title).Should().BeApproximately(80, .1);
            Canvas.GetTop(title).Should().BeApproximately(90, .1);
            title.Width.Should().BeApproximately(120, .1);
            title.Height.Should().BeApproximately(60, .1);
            title.FontSize.Should().BeLessThan(24);
            title.Padding.Top.Should().BeGreaterThan(0);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LongChartTitle_isReducedToFitTheNarrowChartFrame()
    {
        await Session.Dispatch(() =>
        {
            const double chartWidth = 180;
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                Title = "Regional revenue by quarter",
                ChartTitleFontSize = 24,
                ShowLegend = false,
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["Q1", "Q2"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Revenue", Values = [1, 2] }],
                PlotArea = new PlotRect(0, 72, chartWidth, 40),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), chartWidth, 120);
            var title = canvas.Children.OfType<TextBlock>().Single(text => text.Text == chart.Title);
            title.Measure(Size.Infinity);

            title.FontSize.Should().BeLessThan(chart.ChartTitleFontSize,
                "the title's natural width is larger than the chart frame");
            title.DesiredSize.Width.Should().BeLessThanOrEqualTo(chartWidth + 0.1,
                $"the fitted font size is {title.FontSize:0.##} pt and the measured width is {title.DesiredSize.Width:0.##} px; " +
                "the rendered text must stay inside the chart frame");
            Canvas.GetLeft(title).Should().BeGreaterThanOrEqualTo(0);
            (Canvas.GetLeft(title) + title.DesiredSize.Width).Should().BeLessThanOrEqualTo(chartWidth + 0.1);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ExtraLongChartTitle_usesEllipsisAtTheMinimumFontSize()
    {
        await Session.Dispatch(() =>
        {
            const double chartWidth = 140;
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                Title = "Regional revenue by fiscal quarter across all markets",
                ChartTitleFontSize = 24,
                ShowLegend = false,
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["Q1", "Q2"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Revenue", Values = [1, 2] }],
                PlotArea = new PlotRect(0, 72, chartWidth, 40),
                TextMeasurer = new AvaloniaTextMeasurer(),
            };

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), chartWidth, 120);
            var title = canvas.Children.OfType<TextBlock>().Single(text => text.Text == chart.Title);
            title.Measure(new Size(chartWidth, double.PositiveInfinity));

            title.FontSize.Should().Be(ChartTitleFit.MinimumFontSize);
            title.TextTrimming.Should().Be(TextTrimming.CharacterEllipsis);
            Canvas.GetLeft(title).Should().BeGreaterThanOrEqualTo(0);
            (Canvas.GetLeft(title) + title.DesiredSize.Width).Should().BeLessThanOrEqualTo(chartWidth);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task BottomLegend_wrapsLongEntriesWithoutDrawingPastTheChartFrame()
    {
        await Session.Dispatch(() =>
        {
            const double chartWidth = 220;
            var chart = new ChartModel
            {
                Type = ChartType.Line,
                ShowLegend = true,
                LegendPosition = ChartLegendPosition.Bottom,
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["Q1", "Q2"],
                Series =
                [
                    new ChartSeriesData { SeriesIndex = 0, Name = "North Region Net Revenue", Values = [10, 20] },
                    new ChartSeriesData { SeriesIndex = 1, Name = "South Region Net Revenue", Values = [15, 25] },
                ],
                PlotArea = new PlotRect(0, 0, chartWidth, 140),
                TextMeasurer = new AvaloniaTextMeasurer(),
                ChartWidth = chartWidth,
                ChartHeight = 180,
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), chartWidth, 180);
            var labels = canvas.Children.OfType<TextBlock>()
                .Where(text => text.Text is "North Region Net Revenue" or "South Region Net Revenue")
                .ToArray();

            labels.Should().HaveCount(2);
            labels.Select(Canvas.GetTop).Distinct().Should().HaveCount(2,
                "the long horizontal entries must occupy separate rows");
            labels.All(label =>
            {
                var width = double.IsNaN(label.Width) ? label.DesiredSize.Width : label.Width;
                return Canvas.GetLeft(label) >= 0 && Canvas.GetLeft(label) + width <= chartWidth + 0.1;
            }).Should().BeTrue("legend labels must stay within the chart frame");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ThreadedCommentCard_withReplies_isTallEnoughForItsContent()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            window.Width = 1200;
            window.Height = 900;
            var sheet = window.Session.Workbook.AddSheet("CardOverflowFixture");
            window.Session.SelectSheet(sheet.Id);
            var address = new CellAddress(sheet.Id, 1, 1);
            sheet.ThreadedComments[address] = new ThreadedComment("Root text", "Alex")
            {
                Replies = [new CommentReply("A reply", "Sam")],
            };
            window.Session.SelectCell(address);
            window.Show();
            window.RebuildSheetGridForTest();
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            var editor = window.GetVisualDescendants().OfType<Border>()
                .First(b => AutomationProperties.GetAutomationId(b) == "WorksheetThreadedCommentInlineEditor");
            var content = editor.Child.Should().NotBeNull().And.BeOfType<StackPanel>().Subject;
            content.Measure(new global::Avalonia.Size(editor.Width - editor.Padding.Left - editor.Padding.Right, double.PositiveInfinity));

            var available = editor.MaxHeight - editor.Padding.Top - editor.Padding.Bottom - editor.BorderThickness.Top - editor.BorderThickness.Bottom;
            content.DesiredSize.Height.Should().BeLessThanOrEqualTo(available,
                "the card's bottom controls (reply editor, resolve toggle, thread actions, Save/Cancel) must fit " +
                "inside the card instead of spilling below its background");

            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }, CancellationToken.None);
    }
    [Fact]
    public async Task TallSideLegend_RendersEveryLabelWithinItsBounds()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = true, LegendPosition = ChartLegendPosition.Right
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["Q1"],
                Series = Enumerable.Range(0, 12).Select(i => new ChartSeriesData
                    { SeriesIndex = i, Name = $"Series {i}", Values = [i + 1] }).ToArray(),
                PlotArea = new PlotRect(0, 0, 400, 90), TextMeasurer = new AvaloniaTextMeasurer()
            }.WithChartSize(400, 110);
            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 400, 110);
            layout.Legend.Entries.Should().HaveCount(12);
            foreach (var entry in layout.Legend.Entries)
            {
                var label = canvas.Children.OfType<TextBlock>().Single(t => t.Text == entry.Label);
                Canvas.GetLeft(label).Should().BeInRange(layout.Legend.Bounds.Left, layout.Legend.Bounds.Right);
                Canvas.GetTop(label).Should().BeInRange(layout.Legend.Bounds.Top, layout.Legend.Bounds.Bottom);
            }
        }, CancellationToken.None);
    }


    [Fact]
    public async Task AxisTitle_RendersIndividualDrawingMlRuns()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                ShowLegend = false,
                XAxisTitle = "Net revenue",
                XAxisTitleVerbatimXml = """
                    <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                             xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                      <c:tx><c:rich><a:p>
                        <a:r><a:rPr b="1" sz="1100"><a:solidFill><a:srgbClr val="D21428"/></a:solidFill></a:rPr><a:t>Net </a:t></a:r>
                        <a:r><a:rPr i="1" u="sng" strike="sngStrike" baseline="30000" sz="1400"/><a:t>revenue</a:t></a:r>
                      </a:p></c:rich></c:tx>
                    </c:title>
                    """
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A", "B"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "S", Values = [1, 2] }],
                PlotArea = new PlotRect(40, 20, 240, 150), TextMeasurer = new AvaloniaTextMeasurer()
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 320, 220);
            var title = canvas.Children.OfType<TextBlock>().Single(item =>
                item.Inlines?.OfType<global::Avalonia.Controls.Documents.Run>().Any(run => run.Text == "Net ") == true);
            var runs = title.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().ToArray();
            runs.Should().HaveCount(2);
            runs[0].FontWeight.Should().Be(FontWeight.Bold);
            ((ISolidColorBrush)runs[0].Foreground!).Color.Should().Be(Color.FromRgb(210, 20, 40));
            runs[1].FontStyle.Should().Be(FontStyle.Italic);
            runs[1].TextDecorations.Should().HaveCount(2);
            runs[1].BaselineAlignment.Should().Be(BaselineAlignment.Superscript);
            runs[1].FontSize.Should().Be(14);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task AxisTitle_UsesCurrentTextWhenRichXmlIsStale()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false, XAxisTitle = "Updated",
                XAxisTitleVerbatimXml = """
                    <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                             xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                      <c:tx><c:rich><a:p><a:r><a:t>Old</a:t></a:r></a:p></c:rich></c:tx>
                    </c:title>
                    """
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "S", Values = [1] }],
                PlotArea = new PlotRect(40, 20, 240, 150), TextMeasurer = new AvaloniaTextMeasurer()
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 320, 220);
            canvas.Children.OfType<TextBlock>().Should().ContainSingle(item => item.Text == "Updated");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ChartTitle_RendersIndividualDrawingMlRuns()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false, Title = "Net revenue",
                TitleVerbatimXml = """
                    <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                             xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                      <c:tx><c:rich><a:p>
                        <a:r><a:rPr b="1" sz="1200"><a:solidFill><a:srgbClr val="D21428"><a:alpha val="50000"/></a:srgbClr></a:solidFill></a:rPr><a:t>Net </a:t></a:r>
                        <a:r><a:rPr b="0" i="1" sz="1600"/><a:t>revenue</a:t></a:r>
                      </a:p></c:rich></c:tx>
                    </c:title>
                    """
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "S", Values = [1] }],
                PlotArea = new PlotRect(40, 35, 240, 150), TextMeasurer = new AvaloniaTextMeasurer()
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 320, 220);
            var title = canvas.Children.OfType<TextBlock>().Single(item =>
                item.Inlines?.OfType<global::Avalonia.Controls.Documents.Run>().Any(run => run.Text == "Net ") == true);
            var runs = title.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().ToArray();
            runs[0].FontWeight.Should().Be(FontWeight.Bold);
            ((ISolidColorBrush)runs[0].Foreground!).Color.Should().Be(Color.FromArgb(128, 210, 20, 40));
            runs[1].FontWeight.Should().Be(FontWeight.Normal);
            runs[1].FontStyle.Should().Be(FontStyle.Italic);
        }, CancellationToken.None);
    }
}
