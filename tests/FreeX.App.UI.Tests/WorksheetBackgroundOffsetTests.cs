using FluentAssertions;
using FreeX.App.UI;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.UI.Tests;

public sealed class WorksheetBackgroundOffsetTests
{
    [Fact]
    public void OffsetsAccountForCustomAndHiddenDimensions()
    {
        var sheet = new Workbook().AddSheet("Sheet1");
        sheet.DefaultRowHeight = 20;
        sheet.DefaultColumnWidth = 8;
        sheet.RowHeights[2] = 35;
        sheet.HiddenRows.Add(3);
        sheet.FilterHiddenRows.Add(3);
        sheet.GroupHiddenRows.Add(4);
        sheet.ColumnWidths[2] = 15;
        sheet.HiddenCols.Add(3);
        sheet.GroupHiddenCols.Add(4);

        GridView.BackgroundRowOffset(sheet, 6).Should().Be(75);
        var width = ColumnWidthPixelMapper.ColumnWidthToPixels;
        GridView.BackgroundColumnOffset(sheet, 6).Should().Be(2 * width(8) + width(15));
        GridView.BackgroundColumnOffset(sheet, 6, 2).Should().Be(2 * (2 * width(8) + width(15)));
    }

    [Fact]
    public void FrozenAndScrolledSectionsKeepTheirOwnWorksheetOrigins()
    {
        var sections = GridView.BackgroundSections(
            [(1, 0, 20), (3, 20, 20), (6, 40, 20), (7, 60, 20)],
            index => index switch { 1 => 0, 3 => 20, 6 => 80, _ => 0 });

        sections.Should().Equal(
            new GridView.BackgroundSection(0, 40, 0),
            new GridView.BackgroundSection(40, 80, 80));
    }
}
