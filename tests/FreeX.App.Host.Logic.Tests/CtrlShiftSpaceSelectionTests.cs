using System.Windows;
using System.Windows.Input;
using FluentAssertions;
using FreeX.Core.Model;
using SheetGridView = FreeX.App.UI.GridView;

namespace FreeX.App.Host.Tests;

public sealed class CtrlShiftSpaceSelectionTests
{
    [Fact]
    public void WorksheetShortcut_ExpandsToCurrentRegionThenWholeSheet()
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var sheet = workbook.Sheets[0];
                for (uint row = 1; row <= 3; row++)
                    for (uint col = 1; col <= 2; col++)
                        sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * 10 + col));

                var active = new CellAddress(sheet.Id, 2, 2);
                R49MainWindowTestHarness.Invoke(window, "SetActiveCell", active);
                R49MainWindowTestHarness.PumpDispatcher();
                var grid = (SheetGridView)window.FindName("SheetGrid")!;

                PressShortcut(window);
                grid.SelectedRange.Should().Be(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)));
                PressShortcut(window);
                grid.SelectedRange.Should().Be(new GridRange(new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, CellAddress.MaxRow, CellAddress.MaxCol)));
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }

    private static void PressShortcut(MainWindow window)
    {
        var source = PresentationSource.FromVisual(window)!;
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Space)
        {
            RoutedEvent = Keyboard.KeyDownEvent
        };
        window.TryHandleWholeCellKeyboardShortcuts(window, args, ModifierKeys.Control | ModifierKeys.Shift)
            .Should().BeTrue();
        args.Handled.Should().BeTrue();
        R49MainWindowTestHarness.PumpDispatcher();
    }
}
