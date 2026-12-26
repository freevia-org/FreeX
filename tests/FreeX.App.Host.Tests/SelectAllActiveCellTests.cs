using System.Reflection;
using System.Windows.Controls;
using FluentAssertions;
using FreeX.App.Services;
using FreeX.App.UI;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using Microsoft.Extensions.Logging.Abstractions;

namespace FreeX.App.Host.Tests;

public sealed class SelectAllActiveCellTests
{
    [Fact]
    public void SelectAll_PreservesTheActiveCellAndItsFormulaBarText()
    {
        StaTestRunner.Run(() =>
        {
            var workbook = new Workbook("Book1");
            var sheet = workbook.AddSheet("Sheet1");
            var workbookRef = new WorkbookRef { Current = workbook };
            var window = new MainWindow(
                NullLogger<MainWindow>.Instance,
                new ViewportService(),
                new CommandBus(_ => new TestCommandContext(workbookRef.Current)),
                new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()),
                [], workbookRef, workbook, NullUserMessageService.Instance);
            try
            {
                var active = new CellAddress(sheet.Id, 7, 4);
                sheet.SetCell(active, Cell.FromValue(new TextValue("active")));
                window.SetActiveCell(active);
                typeof(MainWindow).GetMethod("SelectAll", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, null);

                var grid = (FreeX.App.UI.GridView)window.FindName("SheetGrid")!;
                grid.ActiveCell.Should().Be(active);
                grid.SelectedRange.Should().Be(new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, CellAddress.MaxRow, CellAddress.MaxCol)));
                ((TextBox)window.FindName("FormulaBar")!).Text.Should().Be("active");
            }
            finally
            {
                MainWindowTestCleanup.CloseWithoutSavePrompt(window);
            }
        });
    }
}
