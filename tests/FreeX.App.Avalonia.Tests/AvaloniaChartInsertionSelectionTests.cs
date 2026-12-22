using System.Reflection;
using Avalonia.Headless;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartInsertionSelectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task InsertChart_SelectsNewChartAndActivatesContext()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var start = new CellAddress(sheet.Id, 1, 1);
                var end = new CellAddress(sheet.Id, 3, 2);
                sheet.SetCell(start, new TextValue("Category"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("North"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("South"));
                sheet.SetCell(end, new NumberValue(20));
                window.Session.SelectRange(new GridRange(start, end));

                InsertChart(window);
                var chart = sheet.Charts.Should().ContainSingle().Subject;
                Field(window, "_selectedDrawingObjectKind").Should().Be(SelectionPaneObjectKind.Chart);
                Field(window, "_selectedDrawingObjectId").Should().Be(chart.Id);
                Field(window, "_selectedChartElementChartId").Should().Be(chart.Id);
                ((AvaloniaRibbonContextSource)Field(window, "_ribbonContextSource")!)
                    .Current.IsActive("chart.selected").Should().BeTrue();
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                sheet.Charts.Should().BeEmpty();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static object? Field(MainWindow window, string name) =>
        typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window);

    private static void InsertChart(MainWindow window) =>
        typeof(MainWindow).GetMethod("InsertChartFromSelection", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [ChartType.Column, ChartLineGrouping.Standard, false, null]);
}
