using FluentAssertions;
using FreeX.Core.Model;
using SheetGridView = FreeX.App.UI.GridView;

namespace FreeX.App.Host.Tests;

public sealed class ProtectedSelectionCornerCycleTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CycleSelectionCorner_RespectsLockedCellSelectionPermission(bool protectedSheet)
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var sheet = workbook.GetSheetAt(0);
                var start = new CellAddress(sheet.Id, 1, 1);
                var topRight = new CellAddress(sheet.Id, 1, 3);
                var bottomRight = new CellAddress(sheet.Id, 3, 3);
                var range = new GridRange(start, bottomRight);
                var unlockedStyle = workbook.RegisterStyle(new CellStyle { Locked = false });
                sheet.SetStyleOnly(1, 1, unlockedStyle);
                sheet.SetStyleOnly(3, 3, unlockedStyle);
                sheet.IsProtected = protectedSheet;
                sheet.ProtectionPermissions.Remove(SheetProtectionPermission.SelectLockedCells);
                window.SetSelectionRange(range, start);
                var grid = (SheetGridView)window.FindName("SheetGrid")!;

                R49MainWindowTestHarness.Invoke(window, "CycleSelectionCorner");

                grid.SelectedRange.Should().Be(range);
                grid.ActiveCell.Should().Be(protectedSheet ? bottomRight : topRight);
                if (protectedSheet)
                {
                    R49MainWindowTestHarness.Invoke(window, "CycleSelectionCorner");
                    grid.SelectedRange.Should().Be(range);
                    grid.ActiveCell.Should().Be(start);
                }
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }
}
