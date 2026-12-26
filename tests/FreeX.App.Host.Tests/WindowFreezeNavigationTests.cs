using System.Windows.Input;
using FluentAssertions;
using FreeX.App.Presentation.FormulaBar;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed class WindowFreezeNavigationTests
{
    [Theory]
    [InlineData(0u, 0u, 1u, 1u)]
    [InlineData(4u, 5u, 5u, 6u)]
    public void CtrlHome_UsesThisWindowsFreezeCountsInsteadOfSharedSheet(
        uint frozenRows, uint frozenColumns, uint expectedRow, uint expectedColumn)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.FrozenRows = 2;
        sheet.FrozenCols = 3;
        var current = new CellAddress(sheet.Id, 20, 20);

        var result = ExcelWorksheetNavigationPlanner.ResolveTarget(
            sheet, sheet.Id, current, Key.Home, Key.None, ModifierKeys.Control,
            false, 10, 10, true, FormulaEditorEnterDirection.Down, frozenRows, frozenColumns);

        result.Should().NotBeNull();
        result!.Value.Target.Should().Be(new CellAddress(sheet.Id, expectedRow, expectedColumn));
    }

    [Fact]
    public void PlainHome_StillMovesToFirstColumnOfCurrentRow()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        var current = new CellAddress(sheet.Id, 20, 20);

        var result = ExcelWorksheetNavigationPlanner.ResolveTarget(
            sheet, sheet.Id, current, Key.Home, Key.None, ModifierKeys.None,
            false, 10, 10, true, FormulaEditorEnterDirection.Down, 4, 5);

        result!.Value.Target.Should().Be(new CellAddress(sheet.Id, 20, 1));
    }
}
