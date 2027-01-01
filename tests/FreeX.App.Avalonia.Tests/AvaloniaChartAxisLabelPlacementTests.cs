using System.Threading;
using Avalonia.Controls;
using Avalonia.Headless;
using FluentAssertions;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using FreeX.Core.IO;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartAxisLabelPlacementTests
{
    [Fact]
    public async Task IndividualLinkedLabelRendersCurrentCellText()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Linked label");
            var sheet = workbook.AddSheet("Data");
            var address = new CellAddress(sheet.Id, 1, 4);
            sheet.SetCell(address, new TextValue("Current"));
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false, DataRange = GridRange.Parse("A1:A1", sheet.Id),
                PointDataLabelFormats = [new(0, 0, CustomTextXml:
                    "<c:tx xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:strRef><c:f>$D$1</c:f><c:strCache><c:pt idx=\"0\"><c:v>Stale</c:v></c:pt></c:strCache></c:strRef></c:tx>")]
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10] }],
                PlotArea = new PlotRect(40, 35, 240, 150), TextMeasurer = new AvaloniaTextMeasurer()
            };
            string[] Labels()
            {
                var projected = LiveChartRangeDataLabelResolver.Apply(workbook, request, sheet.Id);
                var canvas = new AvaloniaChartRenderer(projected.Chart, WorkbookTheme.Office)
                    .Render(ChartLayoutEngine.Layout(projected), 340, 250);
                return canvas.Children.OfType<Canvas>().SelectMany(c => c.Children.OfType<TextBlock>())
                    .Select(label => label.Text ?? "").ToArray();
            }
            Assert.Contains("Current", Labels());
            sheet.SetCell(address, new TextValue("Edited"));
            Assert.Contains("Edited", Labels());
            Assert.DoesNotContain("Stale", Labels());
        }, CancellationToken.None);
    }

    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(ChartAxisTickLabelPosition.Low, AxisSide.Bottom)]
    [InlineData(ChartAxisTickLabelPosition.High, AxisSide.Top)]
    public async Task HorizontalLabelsUseRequestedPlotEdge(ChartAxisTickLabelPosition position, AxisSide expected)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                ShowLegend = false,
                XAxisTickLabelPosition = position,
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["North", "South"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] }],
                PlotArea = new PlotRect(40, 35, 240, 150),
                TextMeasurer = new AvaloniaTextMeasurer(),
                ChartWidth = 340,
                ChartHeight = 250,
            });
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 340, 250);
            var label = canvas.Children.OfType<TextBlock>().Single(t => t.Text == "North");
            ChartAxisLabelPlacement.ResolveSide(AxisSide.Bottom, position).Should().Be(expected);
            if (expected == AxisSide.Top)
                Canvas.GetTop(label).Should().BeLessThan(layout.PlotArea.Top);
            else
                Canvas.GetTop(label).Should().BeGreaterThan(layout.PlotArea.Bottom);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SecondaryLabelsUseTheirOwnPosition()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false, ShowSecondaryAxis = true,
                SecondaryAxisSeriesIndexes = [1], YAxisTickLabelPosition = ChartAxisTickLabelPosition.NextTo,
                SecondaryAxisTickLabelPosition = ChartAxisTickLabelPosition.Low
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["North", "South"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2] },
                    new ChartSeriesData { SeriesIndex = 1, Values = [1000, 2000] }],
                PlotArea = new PlotRect(40, 35, 240, 150), TextMeasurer = new AvaloniaTextMeasurer(),
                ChartWidth = 340, ChartHeight = 250
            });
            var primary = layout.ValueAxis!.Ticks.Select(tick => tick.Label).ToHashSet();
            var secondaryLabel = layout.SecondaryValueAxis!.Ticks.First(tick =>
                tick.Label.Length > 0 && !primary.Contains(tick.Label)).Label;
            double LabelLeft()
            {
                var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 340, 250);
                return Canvas.GetLeft(canvas.Children.OfType<TextBlock>().Single(label => label.Text == secondaryLabel));
            }
            LabelLeft().Should().BeLessThan(layout.PlotArea.Left);
            chart.SecondaryAxisTickLabelPosition = null;
            LabelLeft().Should().BeGreaterThan(layout.PlotArea.Right);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SecondaryAxisLineUsesIndependentStroke()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false, ShowSecondaryAxis = true,
                SecondaryAxisSeriesIndexes = [1], YAxisLineColor = new CellColor(10, 20, 30),
                YAxisLineThickness = 1, SecondaryAxisLineColor = new CellColor(40, 50, 60),
                SecondaryAxisLineThickness = 3.5
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["North", "South"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2] },
                    new ChartSeriesData { SeriesIndex = 1, Values = [1000, 2000] }],
                PlotArea = new PlotRect(40, 35, 240, 150), TextMeasurer = new AvaloniaTextMeasurer(),
                ChartWidth = 340, ChartHeight = 250
            });
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 340, 250);
            var axisLine = canvas.Children.OfType<global::Avalonia.Controls.Shapes.Line>().Single(line =>
                line.StartPoint.X == layout.SecondaryValueAxis!.LinePosition &&
                line.EndPoint.X == layout.SecondaryValueAxis.LinePosition &&
                line.StartPoint.Y != line.EndPoint.Y && line.StrokeThickness == 3.5);
            var brush = Assert.IsAssignableFrom<global::Avalonia.Media.ISolidColorBrush>(axisLine.Stroke);
            brush.Color.Should().Be(global::Avalonia.Media.Color.FromRgb(40, 50, 60));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SecondaryLabelVisibilityIsIndependentOfPrimary()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false, ShowSecondaryAxis = true,
                SecondaryAxisSeriesIndexes = [1], ShowYAxisLabels = false, SecondaryAxisShowLabels = true
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["North", "South"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2] },
                    new ChartSeriesData { SeriesIndex = 1, Values = [1000, 2000] }],
                PlotArea = new PlotRect(40, 35, 240, 150), TextMeasurer = new AvaloniaTextMeasurer(),
                ChartWidth = 340, ChartHeight = 250
            });
            var primary = layout.ValueAxis!.Ticks.Select(tick => tick.Label).ToHashSet();
            var secondaryLabel = layout.SecondaryValueAxis!.Ticks.First(tick =>
                tick.Label.Length > 0 && !primary.Contains(tick.Label)).Label;
            string[] Labels() => new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 340, 250)
                .Children.OfType<TextBlock>().Select(label => label.Text ?? "").ToArray();
            Assert.Contains(secondaryLabel, Labels());
            chart.ShowYAxisLabels = true;
            chart.SecondaryAxisShowLabels = false;
            Assert.DoesNotContain(secondaryLabel, Labels());
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(ChartAxisLabelAlignment.Left)]
    [InlineData(ChartAxisLabelAlignment.Center)]
    [InlineData(ChartAxisLabelAlignment.Right)]
    public async Task CategoryAlignmentUsesTheRequestedSlotEdge(ChartAxisLabelAlignment alignment)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Column, ShowLegend = false, XAxisLabelAlignment = alignment };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["North", "South", "West"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2, 3] }],
                PlotArea = new PlotRect(40, 35, 360, 150), TextMeasurer = new AvaloniaTextMeasurer()
            });
            var axis = layout.CategoryAxis!;
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 450, 250);
            var label = canvas.Children.OfType<TextBlock>().Single(item => item.Text == "South");
            var bounds = ChartAxisLabelPlacement.CategoryBounds(axis.Ticks, 1, 1, axis.Scale);
            var anchor = ChartAxisLabelPlacement.CategoryAnchor(axis.Ticks[1].Position, bounds.Start, bounds.End, alignment);
            Canvas.GetLeft(label).Should().BeApproximately(
                ChartAxisLabelPlacement.AlignedLeft(anchor, label.DesiredSize.Width, alignment), 0.001);
            label.TextAlignment.Should().Be(alignment switch
            {
                ChartAxisLabelAlignment.Left => global::Avalonia.Media.TextAlignment.Left,
                ChartAxisLabelAlignment.Right => global::Avalonia.Media.TextAlignment.Right,
                _ => global::Avalonia.Media.TextAlignment.Center
            });
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(ChartAxisLabelAlignment.Left)]
    [InlineData(ChartAxisLabelAlignment.Right)]
    public async Task BarCategoryLabelsAlignAcrossTheLabelColumn(ChartAxisLabelAlignment alignment)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Bar, ShowLegend = false, XAxisLabelAlignment = alignment };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["Long category", "Short"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2] }],
                PlotArea = new PlotRect(120, 35, 360, 180), TextMeasurer = new AvaloniaTextMeasurer()
            });
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 520, 280);
            var longLabel = canvas.Children.OfType<TextBlock>().Single(item => item.Text == "Long category");
            var shortLabel = canvas.Children.OfType<TextBlock>().Single(item => item.Text == "Short");
            var longEdge = Canvas.GetLeft(longLabel) + (alignment == ChartAxisLabelAlignment.Right ? longLabel.DesiredSize.Width : 0);
            var shortEdge = Canvas.GetLeft(shortLabel) + (alignment == ChartAxisLabelAlignment.Right ? shortLabel.DesiredSize.Width : 0);
            shortEdge.Should().BeApproximately(longEdge, 0.001);
        }, CancellationToken.None);
    }

    private const string HierarchicalCategories = """
        <c:cat xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
          <c:multiLvlStrRef><c:multiLvlStrCache><c:ptCount val="4"/>
            <c:lvl><c:pt idx="0"><c:v>Jan</c:v></c:pt><c:pt idx="1"><c:v>Feb</c:v></c:pt>
              <c:pt idx="2"><c:v>Mar</c:v></c:pt><c:pt idx="3"><c:v>Apr</c:v></c:pt></c:lvl>
            <c:lvl><c:pt idx="0"><c:v>First</c:v></c:pt><c:pt idx="2"><c:v>Second</c:v></c:pt></c:lvl>
          </c:multiLvlStrCache></c:multiLvlStrRef>
        </c:cat>
        """;

    [Fact]
    public async Task DataTableReplacesLeavesButKeepsCategoryGroups()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false, DataTable = new ChartDataTableModel(),
                MultiLevelCategoryXml = [new ChartSeriesRawXmlEntry(0, HierarchicalCategories)]
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["fallback", "fallback", "fallback", "fallback"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Sales", Values = [1, 2, 3, 4] }],
                PlotArea = new PlotRect(40, 35, 600, 300), TextMeasurer = new AvaloniaTextMeasurer()
            };
            var prepared = ChartDataTableLayoutPlanner.PrepareCategoryLabels(request);
            var layout = ChartLayoutEngine.Layout(prepared);
            layout.CategoryAxis!.Ticks.Should().OnlyContain(tick => tick.Label == "");
            layout.CategoryAxis.GroupLabels.Select(group => group.Text).Should().Equal("First", "Second");
            prepared.DataTableRows![0].Should().Equal("", "Jan", "Feb", "Mar", "Apr");

            var visual = AvaloniaChartVisualFactory.Render(chart, request, WorkbookTheme.Office, 680, 380);
            var labels = visual.Canvas.Children.OfType<TextBlock>().Select(label => label.Text).ToArray();
            labels.Should().Contain(["First", "Second"]);
            foreach (var leaf in new[] { "Jan", "Feb", "Mar", "Apr" })
                labels.Count(label => label == leaf).Should().Be(1);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ImportedCategoryHierarchyRendersGroupLabelsAndCanBeHidden()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false,
                MultiLevelCategoryXml = [new ChartSeriesRawXmlEntry(0, HierarchicalCategories)]
            };
            ChartLayout Layout() => ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["fallback", "fallback", "fallback", "fallback"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2, 3, 4] }],
                PlotArea = new PlotRect(40, 35, 1200, 150), TextMeasurer = new AvaloniaTextMeasurer()
            });

            var layout = Layout();
            layout.CategoryAxis!.Ticks.Select(tick => tick.Label).Should().Equal("Jan", "Feb", "Mar", "Apr");
            layout.CategoryAxis.GroupLabels.Select(group => group.Text).Should().Equal("First", "Second");
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 1300, 280);
            var first = canvas.Children.OfType<TextBlock>().Single(label => label.Text == "First");
            var leaf = canvas.Children.OfType<TextBlock>().Single(label => label.Text == "Jan");
            Canvas.GetTop(first).Should().BeGreaterThan(Canvas.GetTop(leaf));

            chart.XAxisNoMultiLevelLabels = true;
            Layout().CategoryAxis!.GroupLabels.Should().BeEmpty();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ImportedCategoryHierarchyHonorsFilteredSourceIndexesAndMalformedXml()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false,
                MultiLevelCategoryXml = [new ChartSeriesRawXmlEntry(0, HierarchicalCategories)]
            };
            ChartLayout Layout() => ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["fallback", "fallback"], SourcePointIndexes = [1, 3],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [2, 4] }],
                PlotArea = new PlotRect(40, 35, 300, 150), TextMeasurer = new AvaloniaTextMeasurer()
            });
            var axis = Layout().CategoryAxis!;
            axis.Ticks.Select(tick => tick.Label).Should().Equal("Feb", "Apr");
            axis.GroupLabels.Select(group => group.Text).Should().Equal("First", "Second");
            chart.MultiLevelCategoryXml = [new ChartSeriesRawXmlEntry(0, "<invalid")];
            Layout().CategoryAxis!.GroupLabels.Should().BeEmpty();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ImportedCategoryHierarchyUsesCurrentWorksheetValues()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Live categories");
            var sheet = workbook.AddSheet("Data");
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("January"));
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false, DataRange = GridRange.Parse("A1:C2", sheet.Id),
                MultiLevelCategoryXml = [new ChartSeriesRawXmlEntry(0,
                    HierarchicalCategories.Replace("<c:multiLvlStrRef>", "<c:multiLvlStrRef><c:f>Data!$A$1:$B$2</c:f>"))]
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["old", "old"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2] }],
                PlotArea = new PlotRect(40, 35, 800, 150), TextMeasurer = new AvaloniaTextMeasurer()
            };
            var projected = LiveChartRangeDataLabelResolver.Apply(workbook, request, sheet.Id);
            var axis = ChartLayoutEngine.Layout(projected).CategoryAxis!;
            axis.Ticks.Select(tick => tick.Label).Should().Equal("January", "");
            axis.GroupLabels.Select(group => group.Text).Should().Equal("Quarter");
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Edited"));
            projected = LiveChartRangeDataLabelResolver.Apply(workbook, request, sheet.Id);
            ChartLayoutEngine.Layout(projected).CategoryAxis!.Ticks[0].Label.Should().Be("Edited");
            chart.MultiLevelCategoryXml[0].RawXml.Should().Contain("Jan");
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(500)]
    public async Task CategoryOffsetControlsRenderedGap(int offset)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false, XAxisLabelOffset = offset
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["North", "South"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] }],
                PlotArea = new PlotRect(40, 35, 240, 150), TextMeasurer = new AvaloniaTextMeasurer()
            });
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 340, 250);
            var label = canvas.Children.OfType<TextBlock>().Single(t => t.Text == "North");
            var fontSize = ChartAxisLabelStyle.FontSize(chart, horizontal: true);
            Canvas.GetTop(label).Should().BeApproximately(
                layout.PlotArea.Bottom + ChartAxisLabelPlacement.CategoryGap(fontSize, offset), 0.001);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(250)]
    public void CategoryOffsetSurvivesXlsxRoundTrip(int offset)
    {
        var workbook = new Workbook("Category offset");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("North"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, XAxisLabelOffset = offset,
            DataRange = GridRange.Parse("A1:B2", sheet.Id)
        });
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        new XlsxFileAdapter().Load(stream).GetSheetAt(0).Charts.Single().XAxisLabelOffset.Should().Be(offset);

        foreach (var type in new[] { ChartType.Column, ChartType.Bar, ChartType.Scatter })
        {
            var chart = sheet.Charts.Single();
            chart.Type = type;
            chart.ShowXAxisMajorGridlines = chart.ShowYAxisMajorGridlines = true;
            chart.ShowXAxisMinorGridlines = chart.ShowYAxisMinorGridlines = true;
            chart.XAxisGridlineThickness = 2;
            chart.YAxisGridlineThickness = 3;
            chart.XAxisMinorGridlineThickness = 4;
            chart.YAxisMinorGridlineThickness = 5;
            using var roundTrip = new MemoryStream();
            new XlsxFileAdapter().Save(workbook, roundTrip);
            roundTrip.Position = 0;
            var loaded = new XlsxFileAdapter().Load(roundTrip).GetSheetAt(0).Charts.Single();
            loaded.XAxisGridlineThickness.Should().Be(2);
            loaded.YAxisGridlineThickness.Should().Be(3);
            loaded.XAxisMinorGridlineThickness.Should().Be(4);
            loaded.YAxisMinorGridlineThickness.Should().Be(5);
        }
    }

    [Theory]
    [InlineData(ChartAxisTickLabelPosition.Low, AxisSide.Left)]
    [InlineData(ChartAxisTickLabelPosition.High, AxisSide.Right)]
    public void VerticalLabelsResolveToRequestedPlotEdge(ChartAxisTickLabelPosition position, AxisSide expected) =>
        ChartAxisLabelPlacement.ResolveSide(AxisSide.Left, position).Should().Be(expected);
}
