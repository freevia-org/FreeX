using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Rows hidden by a filter or by a collapsed outline group were saved visible in .xls: the writer
/// wrote only rows hidden by hand, while the .xlsx and .xlsb writers save all three as hidden rows,
/// as Excel does.
/// </summary>
public sealed class XlsFilterAndGroupHiddenRowsTests
{
    [Fact]
    public void FilterAndGroupHiddenRows_AreSavedHidden()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        for (var row = 1u; row <= 8; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
        sheet.FilterHiddenRows.Add(3);
        sheet.HiddenRows.Add(4);
        sheet.GroupHiddenRows.Add(6);
        sheet.RowOutlineLevels[6] = 1;

        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);

        var saved = new HSSFWorkbook(new MemoryStream(stream.ToArray())).GetSheetAt(0);
        Enumerable.Range(1, 8).Where(row => saved.GetRow(row - 1)?.ZeroHeight == true)
            .Should().Equal(3, 4, 6);
        new LegacyXlsFileAdapter().Load(new MemoryStream(stream.ToArray())).Sheets[0].HiddenRows
            .Should().BeEquivalentTo([3u, 4u, 6u]);
    }

    [Fact]
    public void CollapsedGroups_KeepTheirLevelsAndTheCollapsedMark()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        foreach (var row in new uint[] { 2, 3 })
        {
            sheet.RowOutlineLevels[row] = 1;
            sheet.GroupHiddenRows.Add(row);
        }
        sheet.CollapsedAnchorRows.Add(4);
        foreach (var column in new uint[] { 2, 3 })
        {
            sheet.ColOutlineLevels[column] = 1;
            sheet.GroupHiddenCols.Add(column);
        }
        sheet.CollapsedAnchorCols.Add(4);

        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);

        var saved = (HSSFSheet)new HSSFWorkbook(new MemoryStream(stream.ToArray())).GetSheetAt(0);
        saved.GetRow(1).ZeroHeight.Should().BeTrue();
        saved.GetRow(2).OutlineLevel.Should().Be(1);
        ((HSSFRow)saved.GetRow(3)).RowRecord.Colapsed.Should().BeTrue();
        saved.IsColumnHidden(1).Should().BeTrue();
        saved.IsColumnHidden(2).Should().BeTrue();
        saved.Sheet.ColumnInfos.FindColumnInfo(1)!.OutlineLevel.Should().Be(1);
        saved.Sheet.ColumnInfos.FindColumnInfo(3)!.IsCollapsed.Should().BeTrue();
        saved.IsColumnHidden(3).Should().BeFalse();
        saved.RowSumsBelow.Should().BeTrue();
        saved.RowSumsRight.Should().BeTrue();

        var reopened = new LegacyXlsFileAdapter().Load(new MemoryStream(stream.ToArray())).Sheets[0];
        reopened.GroupHiddenRows.Should().BeEquivalentTo([2u, 3u]);
        reopened.CollapsedAnchorRows.Should().BeEquivalentTo([4u]);
        reopened.HiddenRows.Should().BeEmpty();
        reopened.GroupHiddenCols.Should().BeEquivalentTo([2u, 3u]);
        reopened.CollapsedAnchorCols.Should().BeEquivalentTo([4u]);
        reopened.HiddenCols.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SheetFilterThatHidRows_WarnsThatTheFilterIsNotSaved(bool filtered)
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        for (var row = 1u; row <= 4; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
        if (filtered)
            sheet.FilterHiddenRows.Add(3);
        else
            sheet.HiddenRows.Add(3);

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);

        result.Warnings.Any(w => w.Contains("sheet filter", StringComparison.Ordinal)).Should().Be(filtered);
    }
}
