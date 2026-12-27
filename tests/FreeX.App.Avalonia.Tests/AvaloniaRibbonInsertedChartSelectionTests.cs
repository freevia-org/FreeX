using System.Reflection;
using Avalonia.Headless;
using Avalonia.Threading;
using FluentAssertions;
using Free.Shared.Ribbon;
using FreeX.App.Avalonia.Ribbon;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.Core.Model;
using FreeX.Ribbon.Definitions;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaRibbonInsertedChartSelectionTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task InsertChartButton_SelectsTheNewChart() => Headless.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        try
        {
            window.Show();
            var sheet = window.Session.ActiveSheet;
            for (var row = 1u; row <= 3; row++)
            {
                sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"Item {row}"));
                sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
            }

            window.Session.SelectRange(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)));

            var select = typeof(MainWindow)
                .GetMethod("SelectRibbonInsertedChart", BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate<Action<Guid>>(window);
            var lastStatus = "";
            var registry = AvaloniaRibbonComposition.BuildRegistry(
                () => window.Session,
                status => lastStatus = status,
                new AvaloniaRibbonHostCallbacks { ChartInserted = select });
            var id = FreeXRibbonCommandCatalog.Enumerate(AvaloniaRibbonComposition.BuildDefinition())
                .First(command => ChartCommandWorkflowPlanner.ChartTypeForRibbonCommand(command.Value) == ChartType.Column);
            registry.TryGet(id, out var button).Should().BeTrue();

            button!.Execute(new RibbonCommandContext(new Dictionary<string, object?>()));
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);

            var chart = sheet.Charts.Should().ContainSingle(lastStatus).Which;
            window.SelectedDrawingObjectKindForTest.Should().Be(SelectionPaneObjectKind.Chart);
            window.SelectedDrawingObjectIdForTest.Should().Be(chart.Id);
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }

        return true;
    }, CancellationToken.None);
}
