using System.Reflection;
using System.Threading;

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;

using FluentAssertions;

using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartDataTableHostTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task RadarTable_PreservesLabelsAroundSpokes() =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Radar, ShowLegend = false, ShowXAxisLabels = true,
                DataTable = new ChartDataTableModel(),
                DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 1, 1)),
                EmbeddedSeriesData = [new ChartEmbeddedSeriesData(0, "Sales", ["North", "East", "South"], [4, 5, 6])]
            };
            var request = global::FreeX.App.Presentation.Charts.ChartLayoutRequestBuilder.TryBuild(
                chart, new global::FreeX.App.Presentation.Charts.PlotRect(20, 20, 360, 240),
                (uint row, uint col, out double value, out string text) => { value = 0; text = ""; return false; },
                new global::FreeX.App.Avalonia.Charts.AvaloniaTextMeasurer())!;
            var visual = global::FreeX.App.Avalonia.Charts.AvaloniaChartVisualFactory.Render(
                chart, request, WorkbookTheme.Office, 400, 280);
            var labels = visual.Canvas.Children.OfType<TextBlock>().Select(label => label.Text).ToArray();
            // Each category appears once around the radar and once in the table header.
            foreach (var category in new[] { "North", "East", "South" })
                labels.Count(label => label == category).Should().Be(2);
            chart.ShowXAxisLabels.Should().BeTrue();
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task RotatedBottomTitle_ReservesSpaceBelowTable() =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false, XAxisTitle = "Long horizontal title",
                XAxisTitleFontSize = 20, XAxisTitleRotation = 90 * 60000,
                DataTable = new ChartDataTableModel(),
                DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 1, 1)),
                EmbeddedSeriesData = [new ChartEmbeddedSeriesData(0, "Sales", ["Q1", "Q2"], [4, 5])]
            };
            var request = global::FreeX.App.Presentation.Charts.ChartLayoutRequestBuilder.TryBuild(
                chart, new global::FreeX.App.Presentation.Charts.PlotRect(20, 20, 500, 400),
                (uint row, uint col, out double value, out string text) => { value = 0; text = ""; return false; },
                new global::FreeX.App.Avalonia.Charts.AvaloniaTextMeasurer())!;
            var visual = global::FreeX.App.Avalonia.Charts.AvaloniaChartVisualFactory.Render(
                chart, request, WorkbookTheme.Office, 540, 440);
            var title = visual.Canvas.Children.OfType<TextBlock>().Single(label => label.Text == chart.XAxisTitle);
            var header = visual.Canvas.Children.OfType<TextBlock>().Last(label => label.Text == "Q2");
            title.Measure(global::Avalonia.Size.Infinity);
            var centerY = Canvas.GetTop(title) + title.DesiredSize.Height / 2;
            var rotatedTop = centerY - title.DesiredSize.Width / 2;
            rotatedTop.Should().BeGreaterThan(Canvas.GetTop(header) + header.Height);
            return true;
        }, CancellationToken.None);

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Bar)]
    public Task AutomaticBottomTitle_AppearsBelowDataTable(ChartType type) =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = type, ShowLegend = false, XAxisTitle = "Horizontal title",
                DataTable = new ChartDataTableModel(),
                EmbeddedSeriesData = [new ChartEmbeddedSeriesData(0, "Sales", ["Q1", "Q2"], [4, 5])],
                DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 1, 1))
            };
            var request = global::FreeX.App.Presentation.Charts.ChartLayoutRequestBuilder.TryBuild(
                chart, new global::FreeX.App.Presentation.Charts.PlotRect(20, 20, 360, 240),
                (uint row, uint col, out double value, out string text) => { value = 0; text = ""; return false; },
                new global::FreeX.App.Avalonia.Charts.AvaloniaTextMeasurer())!;
            var visual = global::FreeX.App.Avalonia.Charts.AvaloniaChartVisualFactory.Render(
                chart, request, WorkbookTheme.Office, 400, 280);
            var title = visual.Canvas.Children.OfType<TextBlock>().Single(label => label.Text == "Horizontal title");
            var tableValue = visual.Canvas.Children.OfType<TextBlock>().Last(label => label.Text == "Q2");
            title.Measure(global::Avalonia.Size.Infinity);
            (Canvas.GetTop(title)).Should().BeGreaterThan(Canvas.GetTop(tableValue) + tableValue.DesiredSize.Height);
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task NarrowChartTable_FitsLongHeadersWithinFinalPlotWidth() =>
        Session.Dispatch(() =>
        {
            const string name = "International revenue forecast";
            var chart = new ChartModel
            {
                Type = ChartType.Column, FirstRowIsHeader = true, ShowLegend = false,
                DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 1, 1)),
                DataTable = new ChartDataTableModel { ShowLegendKeys = true, FontSize = 12 },
                EmbeddedSeriesData =
                [
                    new ChartEmbeddedSeriesData(0, name, ["Q1", "Q2"], [4, 5]),
                    new ChartEmbeddedSeriesData(1, "Operating expenses forecast", ["Q1", "Q2"], [6, 7])
                ]
            };
            var measurer = new global::FreeX.App.Avalonia.Charts.AvaloniaTextMeasurer();
            var request = global::FreeX.App.Presentation.Charts.ChartLayoutRequestBuilder.TryBuild(
                chart, new global::FreeX.App.Presentation.Charts.PlotRect(20, 20, 500, 240),
                (uint row, uint col, out double value, out string text) => { value = 0; text = ""; return false; },
                measurer)!;
            var visual = global::FreeX.App.Avalonia.Charts.AvaloniaChartVisualFactory.Render(
                chart, request, WorkbookTheme.Office, 540, 280);
            // The series name sits in the column left of the plot; the plot moves right (up to 40%
            // of its width) and the table font shrinks until the name fits.
            var header = visual.Canvas.Children.OfType<TextBlock>().Last(label => label.Text == name);
            var category = visual.Canvas.Children.OfType<TextBlock>().Single(label => label.Text == "Q1");
            (Canvas.GetLeft(header) + header.Width).Should().BeLessThanOrEqualTo(Canvas.GetLeft(category) + 0.5);
            header.FontSize.Should().BeLessThan(12);
            var measured = measurer.Measure(name, header.FontFamily.Name, header.FontSize, false, false).Width;
            (header.Width - 8).Should().BeGreaterThanOrEqualTo(measured - 1);
            return true;
        }, CancellationToken.None);

    [Theory]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public Task CachedXYTable_RendersIndependentSeriesCoordinates(ChartType type) =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = type, FirstRowIsHeader = true, ShowLegend = false,
                DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 1, 1)),
                DataTable = new ChartDataTableModel { ShowLegendKeys = true },
                EmbeddedSeriesData =
                [
                    new ChartEmbeddedSeriesData(0, "Alpha", ["1", "2"], [4, 5], SizeValues: [9, 8]),
                    new ChartEmbeddedSeriesData(1, "Beta", ["6", "7"], [8, 9], SizeValues: [3, 4])
                ]
            };
            var request = global::FreeX.App.Presentation.Charts.ChartLayoutRequestBuilder.TryBuild(
                chart, new global::FreeX.App.Presentation.Charts.PlotRect(20, 20, 360, 240),
                (uint row, uint col, out double value, out string text) => { value = 0; text = ""; return false; },
                new global::FreeX.App.Avalonia.Charts.AvaloniaTextMeasurer())!;
            var visual = global::FreeX.App.Avalonia.Charts.AvaloniaChartVisualFactory.Render(
                chart, request, WorkbookTheme.Office, 400, 280);
            var labels = visual.Canvas.Children.OfType<TextBlock>().Select(label => label.Text).ToArray();
            labels.Should().Contain(["Alpha X", "Alpha", "Beta X", "Beta", "1", "6", "4", "8"]);
            if (type == ChartType.Bubble)
                labels.Should().Contain(["Alpha Size", "Beta Size", "9", "3"]);
            return true;
        }, CancellationToken.None);

    [Theory]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public Task UnresolvedTableRows_UseTheSameIndependentCoordinatesAsTheSharedPlanner(ChartType type) =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = type, ShowLegend = false, DataTable = new ChartDataTableModel { ShowLegendKeys = true }
            };
            var request = new global::FreeX.App.Presentation.Charts.ChartLayoutRequest
            {
                Chart = chart, Categories = [],
                Series =
                [
                    new() { SeriesIndex = 0, Name = "Alpha", XValues = [1], XDisplayValues = ["01"], Values = [4], SizeValues = [9] },
                    new() { SeriesIndex = 1, Name = "Beta", XValues = [6], XDisplayValues = ["06"], Values = [8], SizeValues = [3] }
                ],
                PlotArea = new global::FreeX.App.Presentation.Charts.PlotRect(20, 20, 360, 240),
                TextMeasurer = new global::FreeX.App.Avalonia.Charts.AvaloniaTextMeasurer()
            };
            var visual = global::FreeX.App.Avalonia.Charts.AvaloniaChartVisualFactory.Render(
                chart, request, WorkbookTheme.Office, 400, 280);
            var labels = visual.Canvas.Children.OfType<TextBlock>().Select(label => label.Text).ToArray();
            labels.Should().Contain(["Alpha X", "Alpha", "Beta X", "Beta", "01", "06", "4", "8"]);
            if (type == ChartType.Bubble)
                labels.Should().Contain(["Alpha Size", "Beta Size", "9", "3"]);
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task CachedStockTable_UsesAuthoredDimensionNames() =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Stock,
                StockSubtype = StockChartSubtype.VolumeHighLowClose,
                FirstRowIsHeader = true,
                ShowLegend = false,
                DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 1, 1)),
                DataTable = new ChartDataTableModel { ShowLegendKeys = true },
                EmbeddedSeriesData =
                [
                    new ChartEmbeddedSeriesData(0, "Peak", ["D1"], [15], StockVolumeValues: [100], StockVolumeName: "Trades"),
                    new ChartEmbeddedSeriesData(1, "Floor", ["D1"], [8]),
                    new ChartEmbeddedSeriesData(2, "Close", ["D1"], [12])
                ]
            };
            var request = global::FreeX.App.Presentation.Charts.ChartLayoutRequestBuilder.TryBuild(
                chart, new global::FreeX.App.Presentation.Charts.PlotRect(20, 20, 360, 240),
                (uint row, uint col, out double value, out string text) => { value = 0; text = ""; return false; },
                new global::FreeX.App.Avalonia.Charts.AvaloniaTextMeasurer())!;
            var visual = global::FreeX.App.Avalonia.Charts.AvaloniaChartVisualFactory.Render(
                chart, request, WorkbookTheme.Office, 400, 280);
            var labels = visual.Canvas.Children.OfType<TextBlock>().Select(label => label.Text).ToArray();
            labels.Should().Contain(["Trades", "Peak", "Floor", "Close", "D1", "100", "15"]);
            return true;
        }, CancellationToken.None);

    [Fact]
    public async Task WorksheetChart_RendersDataTableHeadersAndSourceValues()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Q2"));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
                sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new TextValue("Q3"));
                sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(30));
                var chart = new ChartModel
                {
                    Type = ChartType.Column,
                    DataRange = new GridRange(
                        new CellAddress(sheet.Id, 1, 1),
                        new CellAddress(sheet.Id, 4, 2)),
                    ShowLegend = false,
                    YAxisTitle = "Revenue",
                    DataTable = new ChartDataTableModel { ShowLegendKeys = true },
                };
                sheet.Charts.Add(chart);
                window.Session.UpdateViewportSize(881, 1440);

                var overlay = new Canvas();
                typeof(MainWindow).GetMethod("AddChartOverlays", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [overlay, window.Session.Viewport]);

                var visual = overlay.Children.Single(child =>
                    AutomationProperties.GetAutomationId(child) == $"Chart{chart.Id:N}");
                var chartLabels = visual.GetVisualDescendants().OfType<TextBlock>().ToArray();
                var labels = chartLabels.Select(label => label.Text).ToArray();
                labels.Should().Contain("Sales");
                labels.Should().NotContain("* Sales", "the legend key is drawn as a colored shape");
                labels.Should().Contain("Q1");
                labels.Should().Contain("10");
                labels.Should().Contain("Q3");
                labels.Should().Contain("30");
                // Excel's series-by-category table: categories head the columns under the plot (in
                // place of the category axis labels) and the series name sits left of the plot.
                labels.Count(label => label == "Q1").Should().Be(1, "the table header replaces the category axis labels");
                var categoryHeader = chartLabels.Single(label => label.Text == "Q1");
                var seriesName = chartLabels.Last(label => label.Text == "Sales");
                Canvas.GetLeft(categoryHeader).Should().BeGreaterThan(28,
                    "the category columns align with the final plot after the value-axis title gutter is applied");
                (Canvas.GetLeft(seriesName) + seriesName.Width).Should().BeLessThanOrEqualTo(Canvas.GetLeft(categoryHeader) + 0.5,
                    "the series-name column sits left of the plot area");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task WorksheetVolumeStockChart_RendersAllOhlcAndVolumeDataTableDimensions()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                var headers = new[] { "Date", "Volume", "Open", "High", "Low", "Close" };
                for (var index = 0; index < headers.Length; index++)
                    sheet.SetCell(new CellAddress(sheet.Id, 1, (uint)index + 1), new TextValue(headers[index]));

                var firstRow = new object[] { "D1", 100d, 18d, 22d, 16d, 20d };
                var secondRow = new object[] { "D2", 200d, 20d, 25d, 19d, 24d };
                foreach (var (values, row) in new[] { (firstRow, 2u), (secondRow, 3u) })
                {
                    for (var index = 0; index < values.Length; index++)
                    {
                        var address = new CellAddress(sheet.Id, row, (uint)index + 1);
                        if (values[index] is string text)
                            sheet.SetCell(address, new TextValue(text));
                        else
                            sheet.SetCell(address, new NumberValue((double)values[index]));
                    }
                }

                var chart = new ChartModel
                {
                    Type = ChartType.Stock,
                    StockSubtype = StockChartSubtype.VolumeOpenHighLowClose,
                    DataRange = new GridRange(
                        new CellAddress(sheet.Id, 1, 1),
                        new CellAddress(sheet.Id, 3, 6)),
                    ShowLegend = false,
                    DataTable = new ChartDataTableModel { ShowLegendKeys = true },
                };
                sheet.Charts.Add(chart);
                window.Session.UpdateViewportSize(881, 1440);

                var overlay = new Canvas();
                typeof(MainWindow).GetMethod("AddChartOverlays", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [overlay, window.Session.Viewport]);

                var visual = overlay.Children.Single(child =>
                    AutomationProperties.GetAutomationId(child) == $"Chart{chart.Id:N}");
                var labels = visual.GetVisualDescendants().OfType<TextBlock>()
                    .Select(label => label.Text)
                    .ToArray();
                labels.Should().Contain(["Volume", "Open", "High", "Low", "Close"]);
                labels.Should().NotContain("* Volume", "the legend key is drawn as a colored shape");
                labels.Should().Contain(["D1", "100", "18", "22", "16", "20", "D2", "200", "24"]);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
