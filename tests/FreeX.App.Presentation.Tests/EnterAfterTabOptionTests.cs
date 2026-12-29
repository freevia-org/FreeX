using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests;

public sealed class EnterAfterTabOptionTests
{
    [Fact]
    public void EnterAfterTab_SkipsHiddenAndFilteredRowsAtTheStartColumn()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.HiddenRows.Add(2);
        sheet.FilterHiddenRows.Add(3);
        var current = new CellAddress(sheet.Id, 1, 8);

        ExcelWorksheetNavigationPlanner.GetEnterAfterTabTarget(current, 6, sheet: sheet)
            .Should().Be(new CellAddress(sheet.Id, 4, 6));
        ExcelWorksheetNavigationPlanner.GetEnterAfterTabTarget(current, 6, false, sheet)
            .Should().Be(current);
    }

    [Theory]
    [InlineData(true, 2u, 2u)]
    [InlineData(false, 1u, 4u)]
    public void EnterAfterTab_RespectsMoveSelectionOption(bool move, uint row, uint col)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var current = new CellAddress(sheet.Id, 1, 4);

        ExcelWorksheetNavigationPlanner.GetEnterAfterTabTarget(current, 2, move)
            .Should().Be(new CellAddress(sheet.Id, row, col));
    }
}
