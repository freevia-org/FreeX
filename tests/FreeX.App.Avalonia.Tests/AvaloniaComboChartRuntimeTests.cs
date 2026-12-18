using System.Reflection;
using System.Threading;
using Avalonia.Headless;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FluentAssertions;

using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Headless runtime proof that the Chart Design/Combo Chart ribbon route performs the same immediate
/// shared mutation as WPF, rather than opening the Avalonia-only dialog and falling into its unsupported
/// status guard.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class AvaloniaComboChartRuntimeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ChartContextMenu_OpensPerSeriesComboEditorAndAppliesChanges()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("Combo editor");
            window.Session.SelectSheet(sheet.Id);
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Revenue"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Costs"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("North"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new NumberValue(20));
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                FirstColIsCategories = true,
                DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 3))
            };
            sheet.Charts.Add(chart);
            window.Show();
            try
            {
                InvokePrivate(window, "SelectChart", chart);
                InvokePrivate(window, "DispatchDrawingObjectContextMenuCommand", new global::Free.Shared.Ribbon.RibbonCommandId("FormatComboChart"));
                Dispatcher.UIThread.RunJobs();
                var dialog = window.OwnedWindows.Single(w => w.IsVisible);
                var controls = dialog.GetVisualDescendants().ToArray();
                controls.OfType<ScrollViewer>().Should().ContainSingle(c => AutomationProperties.GetAutomationId(c) == "ChartComboSeriesList");
                controls.OfType<TextBlock>().Should().Contain(c => c.Text == "Costs");
                var line = controls.OfType<CheckBox>().Single(c => AutomationProperties.GetAutomationId(c) == "ChartComboLineCheck1");
                var secondary = controls.OfType<CheckBox>().Single(c => AutomationProperties.GetAutomationId(c) == "ChartComboSecondaryCheck1");
                line.IsChecked = true;
                secondary.IsChecked = true;
                controls.OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "ChartComboOkButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                chart.UseComboLineForSecondarySeries.Should().BeTrue();
                chart.ComboLineSeriesIndexes.Should().Equal(1);
                chart.ShowSecondaryAxis.Should().BeTrue();
                chart.SecondaryAxisSeriesIndexes.Should().Equal(1);
                window.Session.CanUndo.Should().BeTrue();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ComboChartRibbonCommand_TogglesTheSelectedChartThroughSharedCommandPath()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("ComboToggleFixture");
            window.Session.SelectSheet(sheet.Id);

            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Series A"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Series B"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("North"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new NumberValue(20));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("South"));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(15));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 3), new NumberValue(25));

            var chart = new ChartModel
            {
                Type = ChartType.Column,
                FirstColIsCategories = true,
                ComboLineSeriesIndexes = [1],
                DataRange = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 6, 3)),
            };
            sheet.Charts.Add(chart);

            InvokePrivate(window, "SelectChart", chart);
            var menuBuilder = typeof(MainWindow).GetMethod("BuildDrawingObjectRibbonMenu", BindingFlags.Static | BindingFlags.NonPublic)!;
            var chartMenu = (global::Free.Shared.Ribbon.RibbonMenu)menuBuilder.Invoke(null,
                [SelectionPaneObjectKind.Chart, false, false, false, false])!;
            chartMenu.Items.Should().ContainSingle(item => item.CommandId.HasValue && item.CommandId.Value.Value == "FormatComboChart");
            var pictureMenu = (global::Free.Shared.Ribbon.RibbonMenu)menuBuilder.Invoke(null,
                [SelectionPaneObjectKind.Picture, false, false, false, false])!;
            pictureMenu.Items.Should().NotContain(item => item.CommandId.HasValue && item.CommandId.Value.Value == "FormatComboChart");
            var commands = (IReadOnlyDictionary<string, Action>)InvokePrivate(
                window, "BuildContextualTabCommands")!;

            chart.UseComboLineForSecondarySeries.Should().BeFalse();
            commands["Combo Chart"]();

            chart.UseComboLineForSecondarySeries.Should().BeTrue();
            window.Session.CanUndo.Should().BeTrue();

            commands["Combo Chart"]();
            chart.UseComboLineForSecondarySeries.Should().BeFalse();

            // WPF can also turn off a loaded combo chart whose source now exposes only one data
            // series. The Avalonia dialog's SupportsCombo gate rejects that state, but WPF's
            // immediate ComboToggle intentionally remains available while the overlay is active.
            var oneSeriesChart = new ChartModel
            {
                Type = ChartType.Column,
                FirstColIsCategories = true,
                UseComboLineForSecondarySeries = true,
                ComboLineSeriesIndexes = [1],
                DataRange = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 6, 2)),
            };
            sheet.Charts.Add(oneSeriesChart);
            InvokePrivate(window, "SelectChart", oneSeriesChart);
            commands["Combo Chart"]();
            oneSeriesChart.UseComboLineForSecondarySeries.Should().BeFalse();

            window.AllowCloseWithoutDirtyPromptForParityCapture();

            window.Close();
        }, CancellationToken.None);
    }

    [Fact]
    public Task ComboLegend_UsesEachSeriesGeometry() =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                ShowLegend = true,
                LegendPosition = ChartLegendPosition.Bottom,
                UseComboLineForSecondarySeries = true,
                ComboLineSeriesIndexes = [1],
                ComboScatterSeriesIndexes = [2],
                SeriesFormats = [new ChartSeriesFormat(1, MarkerStyle: ChartMarkerStyle.Circle)],
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["A", "B", "C"],
                Series =
                [
                    new ChartSeriesData { SeriesIndex = 0, Name = "Columns", Values = [1, 2, 3] },
                    new ChartSeriesData { SeriesIndex = 1, Name = "Line", Values = [2, 3, 4] },
                    new ChartSeriesData { SeriesIndex = 2, Name = "Scatter", Values = [3, 4, 5] }
                ],
                PlotArea = new PlotRect(0, 0, 400, 260),
                TextMeasurer = new AvaloniaTextMeasurer()
            });
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 400, 260);
            var column = layout.Legend.Entries.Single(entry => entry.SeriesIndex == 0).SwatchRect;
            var line = layout.Legend.Entries.Single(entry => entry.SeriesIndex == 1).SwatchRect;
            var scatter = layout.Legend.Entries.Single(entry => entry.SeriesIndex == 2).SwatchRect;

            canvas.Children.OfType<Rectangle>().Count(shape =>
                Math.Abs(global::Avalonia.Controls.Canvas.GetLeft(shape) - column.Left) < 0.01 &&
                Math.Abs(global::Avalonia.Controls.Canvas.GetTop(shape) - column.Top) < 0.01).Should().Be(1);
            canvas.Children.OfType<Line>().Count(shape =>
                Math.Abs(shape.StartPoint.X - line.Left) < 0.01 &&
                Math.Abs(shape.StartPoint.Y - (line.Top + line.Height / 2)) < 0.01 &&
                Math.Abs(shape.EndPoint.X - line.Right) < 0.01).Should().Be(1);
            canvas.Children.OfType<Ellipse>().Count(shape =>
                Math.Abs(global::Avalonia.Controls.Canvas.GetLeft(shape) + shape.Width / 2 - (scatter.Left + scatter.Width / 2)) < 0.01 &&
                Math.Abs(global::Avalonia.Controls.Canvas.GetTop(shape) + shape.Height / 2 - (scatter.Top + scatter.Height / 2)) < 0.01).Should().Be(1);
            return true;
        }, CancellationToken.None);

    private static object? InvokePrivate(MainWindow window, string methodName, params object[] args) =>
        typeof(MainWindow)
            .GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?.Invoke(window, args);
}
