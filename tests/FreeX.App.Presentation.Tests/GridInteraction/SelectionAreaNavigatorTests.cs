using FluentAssertions;
using FreeX.App.Presentation.GridInteraction;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.GridInteraction;

public sealed class SelectionAreaNavigatorTests
{
    [Fact]
    public void AdjacentAreas_PreserveSelectionOrderAndWrapInBothDirections()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        GridRange Area(uint row, uint col) => new(new CellAddress(sheet.Id, row, col), new CellAddress(sheet.Id, row + 1, col + 1));
        GridRange[] areas = [Area(5, 3), Area(1, 1), Area(9, 2)];

        SelectionAreaMove? Move(int index, bool forward) => SelectionAreaNavigator.GetAdjacent(
            workbook, sheet, areas[index], areas, areas[index].End, forward);

        Move(0, true).Should().Be(new SelectionAreaMove(areas[1], areas[1].Start));
        Move(1, true).Should().Be(new SelectionAreaMove(areas[2], areas[2].Start));
        Move(2, true).Should().Be(new SelectionAreaMove(areas[0], areas[0].Start));
        Move(0, false).Should().Be(new SelectionAreaMove(areas[2], areas[2].Start));
        Move(2, false).Should().Be(new SelectionAreaMove(areas[1], areas[1].Start));
        SelectionAreaNavigator.GetAdjacent(workbook, sheet, areas[0], [areas[0]], areas[0].Start, true)
            .Should().BeNull();
    }

    [Fact]
    public void ProtectedSheet_SkipsUnselectableAreasAndFindsSelectableCellWithinArea()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Protected");
        CellAddress Cell(uint row, uint col) => new(sheet.Id, row, col);
        GridRange[] areas = [new(Cell(1, 1), Cell(1, 1)), new(Cell(3, 1), Cell(3, 1)), new(Cell(5, 1), Cell(5, 3))];
        var unlocked = workbook.RegisterStyle(new CellStyle { Locked = false });
        sheet.SetStyleOnly(1, 1, unlocked);
        sheet.SetStyleOnly(5, 2, unlocked);
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Remove(SheetProtectionPermission.SelectLockedCells);

        SelectionAreaNavigator.GetAdjacent(workbook, sheet, areas[0], areas, areas[0].Start, true)
            .Should().Be(new SelectionAreaMove(areas[2], Cell(5, 2)));
    }

    [Fact]
    public void HiddenDimensions_AreSkippedWhenMovingBetweenAreas()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        CellAddress Cell(uint row, uint col) => new(sheet.Id, row, col);
        GridRange[] areas = [new(Cell(1, 1), Cell(2, 1)), new(Cell(3, 3), Cell(4, 4)), new(Cell(6, 6), Cell(6, 6))];
        sheet.HiddenRows.Add(3);
        sheet.FilterHiddenRows.Add(6);
        sheet.HiddenCols.Add(3);

        SelectionAreaNavigator.GetAdjacent(workbook, sheet, areas[0], areas, areas[0].Start, true)
            .Should().Be(new SelectionAreaMove(areas[1], Cell(4, 4)));
        SelectionAreaNavigator.GetAdjacent(workbook, sheet, areas[1], areas, Cell(4, 4), true)
            .Should().Be(new SelectionAreaMove(areas[0], areas[0].Start));
        SelectionAreaNavigator.GetAdjacent(workbook, sheet, areas[0], areas, areas[0].Start, false)
            .Should().Be(new SelectionAreaMove(areas[1], Cell(4, 4)));
    }
}
