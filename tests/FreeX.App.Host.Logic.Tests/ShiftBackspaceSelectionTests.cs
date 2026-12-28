using System.Windows;
using System.Windows.Input;
using FluentAssertions;
using FreeX.Core.Model;
using SheetGridView = FreeX.App.UI.GridView;

namespace FreeX.App.Host.Tests;

public sealed class ShiftBackspaceSelectionTests
{
    [Fact]
    public void ShiftBackspace_SelectsActiveCellWithoutClearingOrEditingIt()
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var sheet = workbook.Sheets[0];
                var active = new CellAddress(sheet.Id, 2, 2);
                sheet.SetCell(active, new TextValue("keep"));
                var selection = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 3));
                window.SetSelectionRange(selection, active);
                R49MainWindowTestHarness.PumpDispatcher();
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, Key.Back)
                {
                    RoutedEvent = Keyboard.KeyDownEvent
                };

                KeyboardShortcutMatcher.TryGetCommandShortcut(Key.Back, Key.None, ModifierKeys.Shift, out _).Should().BeFalse();
                window.TryHandleWholeCellKeyboardShortcuts(window, args, ModifierKeys.Shift).Should().BeTrue();
                R49MainWindowTestHarness.PumpDispatcher();

                var grid = (SheetGridView)window.FindName("SheetGrid")!;
                grid.SelectedRange.Should().Be(new GridRange(active, active));
                grid.SelectedRanges.Should().BeNull();
                sheet.GetValue(active).Should().Be(new TextValue("keep"));
                args.Handled.Should().BeTrue();
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }
}
