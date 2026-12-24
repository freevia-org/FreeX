using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests;

public sealed class EnterAfterTabOptionTests
{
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
