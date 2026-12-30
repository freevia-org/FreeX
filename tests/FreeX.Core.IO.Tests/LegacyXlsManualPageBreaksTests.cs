using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Manual page breaks in an .xls file. Checked in Excel with an Excel-made .xls: breaks Excel shows
/// at row 6 and at columns C and F (the first row and columns of new pages) come through NPOI as row
/// 4 and columns 1 and 4. FreeX loaded them a row and a column early, and an .xls save kept the
/// breaks the file was opened with, whatever was changed in FreeX.
/// </summary>
public sealed class LegacyXlsManualPageBreaksTests
{
    [Fact]
    public void ManualPageBreaks_LoadWhereExcelShowsThem_AndSaveAsChanged()
    {
        var workbook = new LegacyXlsFileAdapter().Load(ExcelStyleFile());
        var sheet = workbook.GetSheetAt(0);
        sheet.RowPageBreaks.Should().BeEquivalentTo([6u]);
        sheet.ColumnPageBreaks.Should().BeEquivalentTo([3u, 6u]);

        // Add a break above row 10, remove the one before column F, and edit a cell.
        sheet.RowPageBreaks.Add(10);
        sheet.ColumnPageBreaks.Remove(6);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(2));
        using var saved = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, saved);

        saved.Position = 0;
        var npoiSheet = new HSSFWorkbook(new MemoryStream(saved.ToArray())).GetSheetAt(0);
        npoiSheet.RowBreaks.Should().BeEquivalentTo([4, 8]);
        npoiSheet.ColumnBreaks.Should().BeEquivalentTo([1]);

        saved.Position = 0;
        var reopened = new LegacyXlsFileAdapter().Load(saved).GetSheetAt(0);
        reopened.RowPageBreaks.Should().BeEquivalentTo([6u, 10u]);
        reopened.ColumnPageBreaks.Should().BeEquivalentTo([3u]);
    }

    // What Excel's file holds for a break at row 6 and at columns C and F.
    private static MemoryStream ExcelStyleFile()
    {
        var workbook = new HSSFWorkbook();
        var sheet = workbook.CreateSheet("Sheet1");
        sheet.CreateRow(0).CreateCell(0).SetCellValue(1);
        sheet.SetRowBreak(4);
        sheet.SetColumnBreak(1);
        sheet.SetColumnBreak(4);
        var stream = new MemoryStream();
        workbook.Write(stream, leaveOpen: true);
        stream.Position = 0;
        return stream;
    }
}
