using System.Reflection;
using FreeX.App.UI;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using static FreeX.App.Host.Tests.DispatcherTestPump;

namespace FreeX.App.Host.Tests;

public sealed class OleObjectSelectionTests
{
    [Fact]
    public void DeleteKey_WithOleObjectSelected_RemovesObjectNotCellContents()
    {
        StaTestRunner.Run(() =>
        {
            var initialWorkbook = new Workbook("Book1");
            initialWorkbook.AddSheet("Sheet1");
            var workbookRef = new WorkbookRef { Current = initialWorkbook };
            var window = new MainWindow(
                NullLogger<MainWindow>.Instance,
                new ViewportService(),
                new CommandBus(_ => new TestCommandContext(workbookRef.Current)),
                new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()),
                [],
                workbookRef,
                initialWorkbook,
                NullUserMessageService.Instance);

            try
            {
                window.Show();
                PumpDispatcher();

                var workbook = workbookRef.Current;
                var sheet = workbook.GetSheetAt(0);
                var anchorCell = new CellAddress(sheet.Id, 1, 1);
                sheet.SetCell(anchorCell, new NumberValue(99));
                var ole = new OleObjectModel();
                sheet.OleObjects.Add(ole);
                var grid = (GridView)window.FindName("SheetGrid");
                grid.SelectedRange = new GridRange(anchorCell, anchorCell);
                grid.SelectedObjectId = ole.Id;
                grid.SelectedObjectKind = ObjectKind.OleObject;

                InvokeExecuteClearSelection(window);
                PumpDispatcher();

                sheet.OleObjects.Should().BeEmpty("Delete on a selected OLE object must remove it");
                sheet.GetCell(anchorCell)!.Value.Should().Be(new NumberValue(99),
                    "Delete on a selected object must not also clear the cell underneath it");
                grid.SelectedObjectKind.Should().Be(ObjectKind.None, "selection must clear after delete");
            }
            finally
            {
                MainWindowTestCleanup.CloseWithoutSavePrompt(window);
                PumpDispatcher();
            }
        });
    }


    private static void InvokeExecuteClearSelection(MainWindow window) =>
        typeof(MainWindow).GetMethod("ExecuteClearSelection", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
}
