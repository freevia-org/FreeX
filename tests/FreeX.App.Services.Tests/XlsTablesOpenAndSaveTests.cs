using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Excel leaves the cells of a table in an .xls file unformatted and draws them with the table
/// style, as it does in .xlsx (checked over COM: every cell of a TableStyleMedium9 table has the
/// default format). FreeX now saves a table to .xls the same way and paints its style when it opens
/// one.
/// </summary>
public sealed class XlsTablesOpenAndSaveTests
{
    [Fact]
    public async Task Table_IsSavedUnformattedAndPaintedAgainOnOpen()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "table.xls");
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Name"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Qty"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("a"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(1));
        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "Sales",
            DisplayName = "Sales",
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)),
            HasAutoFilter = true,
            StyleName = "TableStyleMedium9",
            ShowRowStripes = true,
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Name"));
        table.Columns.Add(new StructuredTableColumnModel(2, "Qty"));
        sheet.StructuredTables.Add(table);
        StructuredTableStyleService.ApplyLoadedTableStyles(workbook);
        var painted = workbook.GetStyle(sheet.GetCell(1, 1)!.StyleId);
        painted.FillColor.Should().NotBeNull();

        await new WorkbookSaveService().SaveAsync(path, new LegacyXlsFileAdapter(), workbook);

        using (var stream = File.OpenRead(path))
        {
            var header = new HSSFWorkbook(stream).GetSheetAt(0).GetRow(0).GetCell(0).CellStyle;
            header.FillPattern.Should().Be(FillPattern.NoFill);
        }

        var opened = await new WorkbookOpenService().LoadAsync(
            path,
            new LegacyXlsFileAdapter(),
            ".xls",
            new FileFormatDescriptor(".xls", "XLS 97-2003 Workbook"));
        var openedSheet = opened.Workbook.Sheets[0];
        openedSheet.StructuredTables.Should().ContainSingle().Which.StyleName.Should().Be("TableStyleMedium9");
        opened.Workbook.GetStyle(openedSheet.GetCell(1, 1)!.StyleId).FillColor.Should().Be(painted.FillColor);
    }
}
