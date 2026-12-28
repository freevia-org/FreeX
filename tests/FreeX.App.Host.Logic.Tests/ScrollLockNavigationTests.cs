using System.Windows.Controls.Primitives;
using System.Windows.Input;
using FluentAssertions;
using FreeX.Core.Model;
using SheetGridView = FreeX.App.UI.GridView;

namespace FreeX.App.Host.Tests;

public sealed class ScrollLockNavigationTests
{
    [Fact]
    public void ScrollLock_ArrowsScrollViewportWithoutMovingSelection()
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var sheet = workbook.Sheets[0];
                var active = new CellAddress(sheet.Id, 3, 3);
                var range = new GridRange(active, new CellAddress(sheet.Id, 5, 5));
                window.SetSelectionRange(range, active);
                var grid = (SheetGridView)window.FindName("SheetGrid")!;
                var vertical = (ScrollBar)window.FindName("VerticalScroll")!;
                var horizontal = (ScrollBar)window.FindName("HorizontalScroll")!;
                vertical.Value = 5;
                horizontal.Value = 5;

                foreach (var (key, row, column) in new[]
                {
                    (Key.Down, 6d, 5d), (Key.Right, 6d, 6d),
                    (Key.Up, 5d, 6d), (Key.Left, 5d, 5d)
                })
                {
                    window.TryScrollWorksheetWithScrollLock(key, ModifierKeys.None, true).Should().BeTrue();
                    vertical.Value.Should().Be(row);
                    horizontal.Value.Should().Be(column);
                    grid.SelectedRange.Should().Be(range);
                    grid.ActiveCell.Should().Be(active);
                }
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }

    [Fact]
    public void ScrollLock_LeavesOtherKeysAndModifiedArrowsForNormalNavigation()
    {
        StaTestRunner.Run(() =>
        {
            var (window, _) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                window.TryScrollWorksheetWithScrollLock(Key.Down, ModifierKeys.None, false).Should().BeFalse();
                window.TryScrollWorksheetWithScrollLock(Key.Down, ModifierKeys.Shift, true).Should().BeFalse();
                window.TryScrollWorksheetWithScrollLock(Key.Right, ModifierKeys.Control, true).Should().BeFalse();
                window.TryScrollWorksheetWithScrollLock(Key.Home, ModifierKeys.None, true).Should().BeFalse();
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }
}
