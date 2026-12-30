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
}
