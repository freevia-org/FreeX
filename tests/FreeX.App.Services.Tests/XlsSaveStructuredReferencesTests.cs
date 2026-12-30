using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.App.Services.Tests;

/// <summary>
/// The Excel 97-2003 format has no structured references. Checked in Excel over COM: a table
/// Sales (A1:C5, totals row) with C2:C4 <c>=[@Qty]*2</c> and E2 <c>=SUM(Sales[Qty])</c> saved as
/// .xls reopens with <c>=Sheet1!$B3*2</c> and <c>=SUM(Sheet1!$B$2:$B$4)</c>. FreeX's .xls writer
/// could not parse them and saved the values instead of the formulas; it now saves what Excel
/// does, and the workbook keeps its structured references after the save.
/// </summary>
public sealed class XlsSaveStructuredReferencesTests
{
    [Fact]
    public async Task StructuredReferences_AreSavedAsTheCellsTheyName()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "tables.xls");
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Name"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Qty"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Total"));
        for (var row = 2u; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row - 1));
            sheet.SetFormula(new CellAddress(sheet.Id, row, 3), "Sales[[#This Row],[Qty]]*2");
        }

        sheet.SetFormula(new CellAddress(sheet.Id, 2, 5), "SUM(Sales[Qty])");
        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "Sales",
            DisplayName = "Sales",
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 3)),
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Name"));
        table.Columns.Add(new StructuredTableColumnModel(2, "Qty"));
        table.Columns.Add(new StructuredTableColumnModel(3, "Total"));
        sheet.StructuredTables.Add(table);

        await new WorkbookSaveService().SaveAsync(path, new LegacyXlsFileAdapter(), workbook);

        using (var stream = File.OpenRead(path))
        {
            var saved = new HSSFWorkbook(stream).GetSheetAt(0);
            saved.GetRow(2).GetCell(2).CellFormula.Should().Be("Sheet1!$B3*2");
            saved.GetRow(1).GetCell(4).CellFormula.Should().Be("SUM(Sheet1!$B$2:$B$4)");
        }

        sheet.GetCell(3, 3)!.FormulaText.Should().Be("Sales[[#This Row],[Qty]]*2");
        sheet.GetCell(2, 5)!.FormulaText.Should().Be("SUM(Sales[Qty])");
    }
}
