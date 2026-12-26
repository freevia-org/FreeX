using System.Reflection;
using System.Windows.Controls;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using Microsoft.Extensions.Logging.Abstractions;

namespace FreeX.App.Host.Tests;

public sealed class FormulaBarActiveCellSelectionTests
{
    [Fact]
    public void FormulaBarEdit_UsesActiveCellWhenSelectionExtendsBackwards()
    {
        StaTestRunner.Run(() =>
        {
            var workbook = new Workbook("Book1");
            var sheet = workbook.AddSheet("Sheet1");
            var first = new CellAddress(sheet.Id, 1, 1);
            var active = new CellAddress(sheet.Id, 3, 3);
            sheet.SetCell(first, new TextValue("first"));
            sheet.SetCell(active, new TextValue("active"));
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
                window.SetSelectionRange(new GridRange(first, active), active);
                var capture = typeof(MainWindow).GetMethod(
                    "CaptureFormulaEditCell", BindingFlags.Instance | BindingFlags.NonPublic)!;
                capture.Invoke(window, null);
                var editCell = typeof(MainWindow).GetField(
                    "_formulaEditCell", BindingFlags.Instance | BindingFlags.NonPublic)!;
                editCell.GetValue(window).Should().Be(active);

                ((TextBox)window.FindName("FormulaBar")).Text = "replacement";
                window.CommitEdit().Should().BeTrue();
                sheet.GetCell(first)!.Value.Should().Be(new TextValue("first"));
                sheet.GetCell(active)!.Value.Should().Be(new TextValue("replacement"));
            }
            finally
            {
                MainWindowTestCleanup.CloseWithoutSavePrompt(window);
            }
        });
    }
}
