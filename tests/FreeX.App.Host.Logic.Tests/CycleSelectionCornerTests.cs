using FluentAssertions;
using FreeX.Core.Model;
using SheetGridView = FreeX.App.UI.GridView;

namespace FreeX.App.Host.Tests;

public sealed class CycleSelectionCornerTests
{
    [Fact]
    public void CycleSelectionCorner_AdvancesFromActiveCellAndPreservesSelection()
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var sheet = workbook.Sheets[0];
                var topLeft = new CellAddress(sheet.Id, 1, 1);
                var topRight = new CellAddress(sheet.Id, 1, 3);
                var bottomRight = new CellAddress(sheet.Id, 3, 3);
                var bottomLeft = new CellAddress(sheet.Id, 3, 1);
                var range = new GridRange(topLeft, bottomRight);
                sheet.SetCell(topRight, new TextValue("top right"));
                window.SetSelectionRange(range, topLeft);
                var grid = (SheetGridView)window.FindName("SheetGrid")!;

                foreach (var expected in new[] { topRight, bottomRight, bottomLeft, topLeft })
                {
                    R49MainWindowTestHarness.Invoke(window, "CycleSelectionCorner");
                    R49MainWindowTestHarness.PumpDispatcher();
                    grid.SelectedRange.Should().Be(range);
                    grid.ActiveCell.Should().Be(expected);
                    sheet.ActiveRow.Should().Be(expected.Row);
                    sheet.ActiveCol.Should().Be(expected.Col);
                }
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }
}
