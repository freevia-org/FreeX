using FreeX.App.Avalonia;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class WorksheetBackgroundLayoutTests
{
    [Fact]
    public void RowsKeepFrozenAndScrolledSectionsAtTheirWorksheetPositions()
    {
        var sheet = new Workbook().AddSheet("Sheet1");
        sheet.DefaultRowHeight = 20;
        sheet.RowHeights[2] = 30;
        sheet.HiddenRows.Add(3);
        sheet.FilterHiddenRows.Add(3);
        var sections = WorksheetBackgroundLayoutPlanner.Rows(sheet,
            [new(1, 20, 0), new(2, 30, 20), new(5, 20, 50), new(6, 20, 70)]);

        Assert.Equal(2, sections.Count);
        Assert.Equal(new WorksheetBackgroundLayoutPlanner.Section(0, 2, 0), sections[0]);
        Assert.Equal(new WorksheetBackgroundLayoutPlanner.Section(2, 2, 70), sections[1]);
        Assert.Equal(-6, WorksheetBackgroundLayoutPlanner.TileOrigin(sections[1].Offset, 16));
    }

    [Fact]
    public void HiddenColumnsDoNotBreakContiguousImageTiles()
    {
        var sheet = new Workbook().AddSheet("Sheet1");
        sheet.DefaultColumnWidth = 10;
        sheet.ColumnWidths[1] = 20;
        sheet.HiddenCols.Add(2);
        var firstWidth = ColumnWidthPixelMapper.ColumnWidthToPixels(20);
        var sections = WorksheetBackgroundLayoutPlanner.Columns(sheet,
            [new(1, firstWidth, 0), new(3, ColumnWidthPixelMapper.ColumnWidthToPixels(10), firstWidth)]);

        Assert.Single(sections);
        Assert.Equal(2, sections[0].Count);
        Assert.Equal(0, WorksheetBackgroundLayoutPlanner.TileOrigin(10, 0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ColumnSectionsUseDisplayedWidthsWhenFormulasAreShown(double scale)
    {
        var sheet = new Workbook().AddSheet("Sheet1");
        sheet.DefaultColumnWidth = 10;
        sheet.ColumnWidths[1] = 20;
        sheet.HiddenCols.Add(2);
        var firstWidth = ColumnWidthPixelMapper.ColumnWidthToPixels(20);
        var defaultWidth = ColumnWidthPixelMapper.ColumnWidthToPixels(10);

        var sections = WorksheetBackgroundLayoutPlanner.Columns(sheet,
            [new(1, firstWidth * scale, 0), new(3, defaultWidth * scale, firstWidth * scale),
             new(6, defaultWidth * scale, 0)], scale);

        Assert.Equal(2, sections.Count);
        Assert.Equal(new WorksheetBackgroundLayoutPlanner.Section(0, 2, 0), sections[0]);
        Assert.Equal(new WorksheetBackgroundLayoutPlanner.Section(2, 1, (firstWidth + 3 * defaultWidth) * scale), sections[1]);
        Assert.Equal(-((firstWidth + 3 * defaultWidth) * scale % 16),
            WorksheetBackgroundLayoutPlanner.TileOrigin(sections[1].Offset, 16));
    }
}
