using FreeX.App.Avalonia;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class WorksheetCellOverlayBoundsTests
{
    [Fact]
    public void OverlayUsesMergedCellExtentAndFallsBackToOrdinaryCell()
    {
        var sheet = new Workbook().AddSheet("Sheet1");
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b2 = new CellAddress(sheet.Id, 2, 2);
        var viewport = new ViewportModel([], [new(1, 20, 0), new(2, 30, 20), new(3, 25, 50)],
            [new(1, 60, 0), new(2, 80, 60), new(3, 70, 140)]);
        sheet.AddMergedRegion(new GridRange(a1, b2));

        Assert.True(MainWindow.TryGetDisplayedCellOverlayBounds(viewport, sheet, b2, false, 1,
            out var left, out var top, out var width, out var height));
        Assert.Equal((0d, 0d, 140d, 50d), (left, top, width, height));
        Assert.True(MainWindow.TryGetDisplayedCellOverlayBounds(viewport, sheet,
            new CellAddress(sheet.Id, 3, 3), false, 1, out left, out top, out width, out height));
        Assert.Equal((140d, 50d, 70d, 25d), (left, top, width, height));
    }

    [Fact]
    public void OverlayUsesVisiblePartOfMergeWhenAnchorIsScrolledAway()
    {
        var sheet = new Workbook().AddSheet("Sheet1");
        sheet.AddMergedRegion(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 3)));
        var viewport = new ViewportModel([], [new(2, 30, 0), new(3, 25, 30)], [new(2, 80, 0), new(3, 70, 80)]);
        Assert.True(MainWindow.TryGetDisplayedCellOverlayBounds(viewport, sheet, new CellAddress(sheet.Id, 1, 1),
            false, 1, out var left, out var top, out var width, out var height));
        Assert.Equal((0d, 0d, 150d, 55d), (left, top, width, height));
    }
}
