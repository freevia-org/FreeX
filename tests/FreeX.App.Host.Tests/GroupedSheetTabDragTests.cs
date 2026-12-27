using System.Reflection;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using Microsoft.Extensions.Logging.Abstractions;

namespace FreeX.App.Host.Tests;

public sealed class GroupedSheetTabDragTests
{
    [Fact]
    public void DragGroupedTab_MovesAllSelectedSheetsInWorkbookOrder()
    {
        StaTestRunner.Run(() =>
        {
            var workbook = new Workbook("Book1");
            var first = workbook.AddSheet("First");
            var second = workbook.AddSheet("Second");
            var third = workbook.AddSheet("Third");
            var fourth = workbook.AddSheet("Fourth");
            var workbookRef = new WorkbookRef { Current = workbook };
            var window = new MainWindow(
                NullLogger<MainWindow>.Instance,
                new ViewportService(),
                new CommandBus(_ => new TestCommandContext(workbookRef.Current)),
                new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()),
                [],
                workbookRef,
                workbook,
                NullUserMessageService.Instance);

            try
            {
                var cell = new CellAddress(first.Id, 1, 1);
                window.SetSelectionRange(new GridRange(cell, cell), cell);
                var grouped = (HashSet<SheetId>)Field("_groupedSheetIds").GetValue(window)!;
                grouped.Clear();
                grouped.Add(first.Id);
                grouped.Add(third.Id);
                Field("_dragSheetTabId").SetValue(window, first.Id);
                Field("_dragSheetTabPendingToIndex").SetValue(window, 3);

                typeof(MainWindow).GetMethod(
                    "CommitPendingSheetTabDragDrop", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, null);

                workbook.Sheets.Select(sheet => sheet.Id)
                    .Should().Equal(second.Id, fourth.Id, first.Id, third.Id);
            }
            finally
            {
                MainWindowTestCleanup.CloseWithoutSavePrompt(window);
            }
        });
    }

    private static FieldInfo Field(string name) =>
        typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
}
