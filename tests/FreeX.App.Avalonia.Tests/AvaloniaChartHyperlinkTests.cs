using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartHyperlinkTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ChartModifierClickNavigatesToWorksheetLink()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var source = window.Session.ActiveSheet;
            var destination = window.Session.Workbook.AddSheet("Links");
            var chart = AddLinkedChart(source);
            window.Show();
            try
            {
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                Invoke(window, "RefreshShell", "test");
                window.UpdateLayout();
                var view = window.GetVisualDescendants().OfType<Grid>()
                    .Single(grid => AutomationProperties.GetAutomationId(grid) == $"Chart{chart.Id:N}");
                var point = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), window)!.Value;
                var modifier = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
                window.MouseMove(point, modifier);
                window.MouseDown(point, MouseButton.Left, modifier | RawInputModifiers.LeftMouseButton);
                window.MouseUp(point, MouseButton.Left, modifier);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(destination.Id, window.Session.ActiveSheet.Id);
                Assert.Equal(4u, window.Session.ActiveCell.Row);
                Assert.Equal(3u, window.Session.ActiveCell.Col);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ChartContextCommandNavigatesToWorksheetLink()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var source = window.Session.ActiveSheet;
            var destination = window.Session.Workbook.AddSheet("Links");
            var chart = AddLinkedChart(source);
            window.Show();
            try
            {
                Invoke(window, "SelectChart", chart);
                var link = Invoke(window, "GetDrawingObjectHyperlink", SelectionPaneObjectKind.Chart, chart.Id);
                Assert.Equal(chart.Hyperlink, link);
                var menu = (global::Free.Shared.Ribbon.RibbonMenu)typeof(MainWindow)
                    .GetMethod("BuildDrawingObjectRibbonMenu", BindingFlags.Static | BindingFlags.NonPublic)!
                    .Invoke(null, [SelectionPaneObjectKind.Chart, false, true, false, false])!;
                Assert.Contains(menu.Items, item => item.CommandId?.Value == "OpenDrawingHyperlink");
                Invoke(window, "DispatchDrawingObjectContextMenuCommand",
                    new global::Free.Shared.Ribbon.RibbonCommandId("OpenDrawingHyperlink"));
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(destination.Id, window.Session.ActiveSheet.Id);
                Assert.Equal(4u, window.Session.ActiveCell.Row);
                Assert.Equal(3u, window.Session.ActiveCell.Col);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
            return true;
        }, CancellationToken.None);
    }

    private static ChartModel AddLinkedChart(Sheet sheet)
    {
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            Left = 0, Top = 0, Width = 150, Height = 80,
            DataRange = GridRange.Parse("A1:B2", sheet.Id),
            Hyperlink = new DrawingObjectHyperlink("Links!C4")
        };
        sheet.Charts.Add(chart);
        return chart;
    }

    private static object? Invoke(MainWindow window, string name, params object?[] args) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);
}
