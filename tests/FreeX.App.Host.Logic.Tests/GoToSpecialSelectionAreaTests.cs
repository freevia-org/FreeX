using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed class GoToSpecialSelectionAreaTests
{
    [Theory]
    [InlineData(GoToSpecialKind.RowDifferences)]
    [InlineData(GoToSpecialKind.ColumnDifferences)]
    public void Differences_UseTheActiveCellInsteadOfTheNormalizedCorner(GoToSpecialKind kind)
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var sheet = workbook.GetSheetAt(0);
                CellAddress Cell(uint row, uint col) => new(sheet.Id, row, col);
                string[,] values = { { "1", "2", "1" }, { "3", "4", "4" } };
                for (uint row = 1; row <= 2; row++)
                    for (uint col = 1; col <= 3; col++)
                        sheet.SetCell(Cell(row, col), new TextValue(values[row - 1, col - 1]));

                var active = Cell(2, 3);
                R49MainWindowTestHarness.Invoke(window, "SetActiveCell", active);
                R49MainWindowTestHarness.Invoke(window, "ExtendSelection", active, Cell(1, 1));
                window.SelectGoToSpecialMatches(kind, showEmptyMessage: false);

                var expected = kind == GoToSpecialKind.RowDifferences
                    ? new[] { Cell(1, 2), Cell(2, 1) }
                    : new[] { Cell(1, 1), Cell(1, 2), Cell(1, 3) };
                window.SheetGrid.SelectedRanges!.SelectMany(r => r.AllCells())
                    .Should().BeEquivalentTo(expected);
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }

    [Fact]
    public void Constants_SearchEverySelectedAreaAndExcludeTheGap()
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var sheet = workbook.GetSheetAt(0);
                var a1 = new CellAddress(sheet.Id, 1, 1);
                var b2 = new CellAddress(sheet.Id, 2, 2);
                var c3 = new CellAddress(sheet.Id, 3, 3);
                foreach (var address in new[] { a1, b2, c3 })
                    sheet.SetCell(address, new TextValue("value"));

                R49MainWindowTestHarness.Invoke(window, "SetActiveCell", a1);
                R49MainWindowTestHarness.Invoke(window, "AddOrMoveAdditionalSelection", c3, false);
                window.SelectGoToSpecialMatches(GoToSpecialKind.Constants, showEmptyMessage: false);

                window.SheetGrid.SelectedRanges!.SelectMany(r => r.AllCells())
                    .Should().BeEquivalentTo(new[] { a1, c3 });
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }
}
