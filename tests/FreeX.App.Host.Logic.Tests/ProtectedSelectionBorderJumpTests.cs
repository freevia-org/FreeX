using FluentAssertions;
using FreeX.App.Presentation.GridInteraction;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed class ProtectedSelectionBorderJumpTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void BorderDoubleClick_RespectsSelectionPermissions(bool protectedSheet, bool extend)
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var sheet = workbook.GetSheetAt(0);
                var start = new CellAddress(sheet.Id, 1, 1);
                var boundary = new CellAddress(sheet.Id, 1, 2);
                var unlocked = new CellAddress(sheet.Id, 1, 3);
                sheet.SetCell(start, new NumberValue(1));
                sheet.SetCell(boundary, new NumberValue(2));
                var unlockedStyle = workbook.RegisterStyle(new CellStyle { Locked = false });
                sheet.SetStyleOnly(1, 1, unlockedStyle);
                sheet.SetStyleOnly(1, 3, unlockedStyle);
                sheet.IsProtected = protectedSheet;
                sheet.ProtectionPermissions.Remove(SheetProtectionPermission.SelectLockedCells);
                window.SetActiveCell(start);

                window.OnSelectionBorderDoubleClicked(GridSelectionBorderEdge.Right, extend);

                var expected = protectedSheet ? unlocked : boundary;
                window.SheetGrid.SelectedRange.Should().Be(extend
                    ? new GridRange(start, expected)
                    : new GridRange(expected, expected));
                window.SheetGrid.ActiveCell.Should().Be(extend ? start : expected);
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }
}
