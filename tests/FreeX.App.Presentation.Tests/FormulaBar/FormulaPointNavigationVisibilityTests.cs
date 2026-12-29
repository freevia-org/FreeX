using Free.Shared.Shell;
using FreeX.App.Presentation.FormulaBar;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.FormulaBar;

public sealed class FormulaPointNavigationVisibilityTests
{
    [Theory]
    [InlineData(FormulaEditorKey.Down, 1u, 1u, 4u, 1u)]
    [InlineData(FormulaEditorKey.Up, 4u, 1u, 1u, 1u)]
    [InlineData(FormulaEditorKey.Right, 1u, 1u, 1u, 4u)]
    [InlineData(FormulaEditorKey.Left, 1u, 4u, 1u, 1u)]
    public void PointingSkipsHiddenAndFilteredDimensions(
        FormulaEditorKey key, uint row, uint col, uint expectedRow, uint expectedCol)
    {
        var sheet = new Workbook("Book").AddSheet("Sheet");
        sheet.HiddenRows.Add(2);
        sheet.FilterHiddenRows.Add(3);
        sheet.HiddenCols.Add(2);
        sheet.GroupHiddenCols.Add(3);
        var target = Target(sheet, new CellAddress(sheet.Id, row, col), key);
        Assert.Equal(new CellAddress(sheet.Id, expectedRow, expectedCol), target);
    }

    [Fact]
    public void PointingLeavesMergedCellAndRespectsRightToLeftDirection()
    {
        var sheet = new Workbook("Book").AddSheet("Sheet");
        CellAddress At(uint col) => new(sheet.Id, 1, col);
        sheet.AddMergedRegion(new GridRange(At(2), At(4)));
        Assert.Equal(At(5), Target(sheet, At(2), FormulaEditorKey.Right));
        sheet.IsRightToLeft = true;
        Assert.Equal(At(5), Target(sheet, At(2), FormulaEditorKey.Left));
        Assert.Equal(At(1), Target(sheet, At(2), FormulaEditorKey.Right));
    }

    [Fact]
    public void PointingPagesAndHomeRespectHiddenDimensions()
    {
        var sheet = new Workbook("Book").AddSheet("Sheet");
        sheet.HiddenRows.Add(4);
        sheet.HiddenCols.Add(1);
        sheet.HiddenCols.Add(3);
        var start = new CellAddress(sheet.Id, 1, 2);
        Assert.Equal(new CellAddress(sheet.Id, 5, 2), Target(sheet, start, FormulaEditorKey.PageDown));
        Assert.Equal(new CellAddress(sheet.Id, 1, 2), Target(sheet, start, FormulaEditorKey.Home));
        Assert.Equal(new CellAddress(sheet.Id, 1, 4), Target(sheet, start, FormulaEditorKey.PageDown, FreeKeyModifiers.Alt));
    }

    private static CellAddress? Target(Sheet sheet, CellAddress current, FormulaEditorKey key,
        FreeKeyModifiers modifiers = FreeKeyModifiers.None) =>
        FormulaRangeEntryPlanner.GetKeyboardSelectionTarget(
            key, FormulaEditorKey.None, modifiers, current, sheet, 3, 1);
}
