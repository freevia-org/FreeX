using System.Reflection;
using System.Threading;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;

using FluentAssertions;

using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Headless proof that an Avalonia chartsheet shows its chart full-window instead of the empty cell
/// grid (WPF parity: <c>MainWindow.Chartsheet.cs</c>), keeps sheet tabs, selects the chart for the
/// Chart Design/Format contextual tabs, and switches back to a normal grid without crashing.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartsheetDisplayTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ActivatingChartsheet_ShowsChartInsteadOfGrid_AndSwitchingBackRestoresGrid()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var data = window.Session.Workbook.AddSheet("Data");
                window.Session.SelectSheet(data.Id);
                for (uint row = 1; row <= 4; row++)
                {
                    data.SetCell(new CellAddress(data.Id, row, 1), new TextValue("Item" + row));
                    data.SetCell(new CellAddress(data.Id, row, 2), new NumberValue(row * 10));
                }

                var embedded = ChartCommandWorkflowPlanner.BuildEmbeddedChartCommand(
                    data,
                    new GridRange(new CellAddress(data.Id, 1, 1), new CellAddress(data.Id, 4, 2)),
                    ChartType.Column);
                window.Session.ExecuteReviewCommand(embedded).Success.Should().BeTrue();
                var chartId = data.Charts.Should().ContainSingle().Subject.Id;

                // Move Chart > New sheet creates a real chartsheet (SheetKind.Chartsheet).
                var move = new MoveChartToNewSheetCommand(data.Id, chartId, "Sales Chart");
                window.Session.ExecuteReviewCommand(move).Success.Should().BeTrue();
                var chartsheetId = window.Session.Workbook.Sheets.Single(sheet => sheet.Name == "Sales Chart").Id;

                window.Session.SelectSheet(chartsheetId);
                Invoke(window, "RefreshShell", "test");

                window.Session.ActiveSheet.IsChartsheet.Should().BeTrue();
                window.IsChartsheetViewShowing.Should().BeTrue("a chartsheet replaces the cell grid with the chart view");

                var host = FindChartsheetHost(window);
                host.Should().NotBeNull();
                host!.Children.Should().NotBeEmpty("the existing chart renderer must paint the chart into the view");
                var chart = window.Session.ActiveSheet.ChartsheetChart!;
                window.Session.ActiveSheet.Charts.Should().ContainSingle();
                GetField<Guid?>(window, "_selectedDrawingObjectId").Should().Be(chart.Id,
                    "the chartsheet chart is implicitly selected so Chart Design/Format apply");
                GetField<SelectionPaneObjectKind?>(window, "_selectedDrawingObjectKind")
                    .Should().Be(SelectionPaneObjectKind.Chart);

                // Back to the data worksheet: the grid returns and the chart view is gone.
                window.Session.SelectSheet(data.Id);
                Invoke(window, "RefreshShell", "test");
                window.IsChartsheetViewShowing.Should().BeFalse();
                FindChartsheetHost(window).Should().BeNull();

                // Move Chart back to the worksheet: the (now empty) chartsheet still shows without crashing.
                window.Session.ExecuteReviewCommand(new MoveChartCommand(chartsheetId, chart.Id, data.Id)).Success.Should().BeTrue();
                window.Session.SelectSheet(chartsheetId);
                Invoke(window, "RefreshShell", "test");
                window.IsChartsheetViewShowing.Should().BeTrue();
                window.Session.ExecuteReviewCommand(new MoveChartCommand(data.Id, chart.Id, chartsheetId)).Success.Should().BeTrue();

                // And again, to prove repeated switching is stable.
                window.Session.SelectSheet(chartsheetId);
                Invoke(window, "RefreshShell", "test");
                window.IsChartsheetViewShowing.Should().BeTrue();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Chartsheet_TitleCanBeSelectedAndDraggedAtViewportSize()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var source = window.Session.ActiveSheet;
                var chart = AddPieChart(source, "Item");
                chart.Title = "Sales";
                chart.Width = 123;
                chart.Height = 87;
                window.Session.ExecuteReviewCommand(new MoveChartToNewSheetCommand(source.Id, chart.Id, "Chart")).Success.Should().BeTrue();
                var sheet = window.Session.Workbook.Sheets.Single(s => s.Name == "Chart");
                window.Session.SelectSheet(sheet.Id);
                window.Show();
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                Invoke(window, "RefreshShell", "test");
                window.UpdateLayout();

                Grid ChartView() => FindChartsheetHost(window)!.GetVisualDescendants().OfType<Grid>()
                    .Single(g => AutomationProperties.GetAutomationId(g) == $"Chart{chart.Id:N}");
                ChartElementMap Map() => (ChartElementMap)((System.Collections.IDictionary)GetField<object>(window, "_lastChartElementMaps"))[chart.Id]!;
                var map = Map();
                var view = ChartView();
                map.Width.Should().BeApproximately(view.Width, .1);
                map.Height.Should().BeApproximately(view.Height, .1);
                map.Width.Should().NotBe(chart.Width);
                var title = new ChartElementRef(ChartElementKind.ChartTitle);
                Point TitlePoint()
                {
                    var center = Map().GetHighlightBounds(title).Single().Center;
                    return ChartView().TranslatePoint(new Point(center.X, center.Y), window)!.Value;
                }

                var point = TitlePoint();
                window.MouseMove(point, RawInputModifiers.None);
                window.MouseDown(point, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                GetField<ChartElementRef?>(window, "_selectedChartElement").Should().Be(title);
                GetField<ChartElementDragSession?>(window, "_elementDrag").Should().NotBeNull("the title press starts a drag");
                window.MouseMove(point + new Vector(35, 25), RawInputModifiers.LeftMouseButton);
                GetField<ChartElementDragSession?>(window, "_elementDrag")!.HasMoved.Should().BeTrue("the pointer moved");
                window.MouseUp(point + new Vector(35, 25), MouseButton.Left, RawInputModifiers.None);
                chart.TitleLayout.Should().NotBeNull();
                chart.TitleLayout!.X.Should().NotBeNull();
                chart.TitleLayout.Y.Should().NotBeNull();
                chart.Width.Should().Be(123);
                chart.Height.Should().Be(87);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MovingChartsheetChartToAnotherWorksheet_KeepsItsOriginalSourceData()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var source = window.Session.ActiveSheet;
                var destination = window.Session.Workbook.AddSheet("Destination");
                var movedChart = AddPieChart(source, "Source");
                var localChart = AddPieChart(destination, "Local");
                source.HiddenRows.Add(3);

                window.Session.ExecuteReviewCommand(
                    new MoveChartToNewSheetCommand(source.Id, movedChart.Id, "Sales Chart")).Success.Should().BeTrue();
                var chartsheet = window.Session.Workbook.Sheets.Single(sheet => sheet.Name == "Sales Chart");
                window.Session.SelectSheet(chartsheet.Id);
                Invoke(window, "RefreshShell", "test");
                ChartLabels(FindChartsheetHost(window)!).Should().Contain("Source2").And.NotContain("Source3");

                window.Session.ExecuteReviewCommand(
                    new MoveChartCommand(chartsheet.Id, movedChart.Id, destination.Id)).Success.Should().BeTrue();
                window.Session.SelectSheet(destination.Id);
                Invoke(window, "RefreshShell", "test");

                var grid = window.GetField<ContentControl>("_sheetGridHost").Content.Should().BeAssignableTo<Control>().Subject;
                var movedVisual = grid.GetVisualDescendants().OfType<Grid>().Single(
                    control => AutomationProperties.GetAutomationId(control) == $"Chart{movedChart.Id:N}");
                var localVisual = grid.GetVisualDescendants().OfType<Grid>().Single(
                    control => AutomationProperties.GetAutomationId(control) == $"Chart{localChart.Id:N}");
                ChartLabels(movedVisual).Should().Contain("Source2").And.Contain("Source4")
                    .And.NotContain("Source3").And.NotContain("Local3");
                ChartLabels(localVisual).Should().Contain("Local2").And.Contain("Local3").And.Contain("Local4");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ChartsheetDataTable_RendersSourceHeadersAndValues()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var source = window.Session.ActiveSheet;
                source.SetCell(new CellAddress(source.Id, 1, 1), new TextValue("Quarter"));
                source.SetCell(new CellAddress(source.Id, 1, 2), new TextValue("Sales"));
                source.SetCell(new CellAddress(source.Id, 2, 1), new TextValue("Q1"));
                source.SetCell(new CellAddress(source.Id, 2, 2), new NumberValue(10));
                source.SetCell(new CellAddress(source.Id, 3, 1), new TextValue("Q2"));
                source.SetCell(new CellAddress(source.Id, 3, 2), new NumberValue(20));
                source.SetCell(new CellAddress(source.Id, 4, 1), new TextValue("Q3"));
                source.SetCell(new CellAddress(source.Id, 4, 2), new NumberValue(30));
                var chart = new ChartModel
                {
                    Type = ChartType.Column,
                    DataRange = new GridRange(
                        new CellAddress(source.Id, 1, 1),
                        new CellAddress(source.Id, 4, 2)),
                    ShowLegend = false,
                    DataTable = new ChartDataTableModel { ShowLegendKeys = true },
                };
                source.Charts.Add(chart);

                window.Session.ExecuteReviewCommand(
                    new MoveChartToNewSheetCommand(source.Id, chart.Id, "Sales Table Chart")).Success.Should().BeTrue();
                var chartsheet = window.Session.Workbook.Sheets.Single(sheet => sheet.Name == "Sales Table Chart");
                window.Session.SelectSheet(chartsheet.Id);
                Invoke(window, "RefreshShell", "test");

                var host = FindChartsheetHost(window);
                host.Should().NotBeNull();
                var labels = ChartLabels(host!).ToArray();
                labels.Should().Contain("Sales");
                labels.Should().NotContain("* Sales");
                host!.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Rectangle>()
                    .Should().Contain(rect => rect.Width == 8 && rect.Height == 8 && rect.Fill != null,
                        "the series name should have a colored legend key");
                labels.Should().Contain("Q1");
                labels.Should().Contain("10");
                labels.Should().Contain("Q3");
                labels.Should().Contain("30");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChartsheetReadsFormattedSourceCellsBeyondTheViewportSample(bool showHiddenData)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var workbook = window.Session.Workbook;
                var source = window.Session.ActiveSheet;
                var formattedCategory = new CellAddress(source.Id, 5_002, 1);
                source.SetCell(formattedCategory, new NumberValue(27));
                source.GetCell(formattedCategory)!.StyleId = workbook.RegisterStyle(new CellStyle
                {
                    NumberFormat = "\"Q\"00",
                });
                source.SetCell(new CellAddress(source.Id, 5_002, 2), new NumberValue(19));
                source.SetCell(new CellAddress(source.Id, 5_001, 1), new TextValue("Hidden sample"));
                source.SetCell(new CellAddress(source.Id, 5_001, 2), new NumberValue(22));
                source.HiddenRows.Add(5_001);
                var chart = new ChartModel
                {
                    Type = ChartType.Pie,
                    DataRange = new GridRange(new CellAddress(source.Id, 1, 1), new CellAddress(source.Id, 5_002, 2)),
                    ShowDataInHiddenRowsAndColumns = showHiddenData,
                    ShowLegend = false,
                    ShowDataLabels = true,
                    ShowDataLabelValue = false,
                    ShowDataLabelCategoryName = true,
                };
                source.Charts.Add(chart);

                window.Session.ExecuteReviewCommand(
                    new MoveChartToNewSheetCommand(source.Id, chart.Id, "Large Source Chart")).Success.Should().BeTrue();
                var chartsheet = workbook.Sheets.Single(sheet => sheet.Name == "Large Source Chart");
                window.Session.SelectSheet(chartsheet.Id);
                Invoke(window, "RefreshShell", "test");

                window.Session.Viewport.ChartDataCells.Should().NotContain(cell => cell.Row >= 5_001);
                var renderedLabels = ChartLabels(FindChartsheetHost(window)!).ToArray();
                renderedLabels.Should().Contain("Q27");
                renderedLabels.Contains("Hidden sample").Should().Be(showHiddenData);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static ChartModel AddPieChart(Sheet sheet, string categoryPrefix)
    {
        for (uint row = 1; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(categoryPrefix + row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
        }

        var chart = new ChartModel
        {
            Type = ChartType.Pie,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2)),
        };
        sheet.Charts.Add(chart);
        return chart;
    }

    private static IEnumerable<string?> ChartLabels(Control chart) =>
        chart.GetVisualDescendants().OfType<TextBlock>().Select(label => label.Text);

    private static Grid? FindChartsheetHost(MainWindow window) =>
        window.GetField<ContentControl>("_sheetGridHost").Content as Grid is { } grid &&
        grid.GetType().Name == "ChartsheetViewHost"
            ? grid
            : null;

    private static void Invoke(MainWindow window, string name, params object[] args) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);

    private static T GetField<T>(MainWindow window, string name) =>
        (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
}

internal static class AvaloniaChartsheetDisplayTestExtensions
{
    public static T GetField<T>(this MainWindow window, string name) =>
        (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
}
