using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxStructuredReferenceQualifierTests
{
    // Excel shows [@Qty] inside Table1 but stores Table1[[#This Row],[Qty]] in the file.
    [Theory]
    [InlineData("[@QTY]*2", "Table1[[#This Row],[Qty]]*2")]
    [InlineData("[@Qty]*[@Price]", "Table1[[#This Row],[Qty]]*Table1[[#This Row],[Price]]")]
    [InlineData("SUM([Qty])", "SUM(Table1[Qty])")]
    [InlineData("Table1[@Price]", "Table1[[#This Row],[Price]]")]
    [InlineData("Table1[[#This Row],[Qty]]", "Table1[[#This Row],[Qty]]")]
    [InlineData("SUM(Table1[Qty])", "SUM(Table1[Qty])")]
    [InlineData("SUM(Table1[[#Totals],[Qty]])", "SUM(Table1[[#Totals],[Qty]])")]
    [InlineData("[@[Qty]:[Price]]", "Table1[[#This Row],[Qty]:[Price]]")]
    [InlineData("\"[@Qty]\"&B2", "\"[@Qty]\"&B2")]
    [InlineData("[1]Sheet1!A1+[@Qty]", "[1]Sheet1!A1+Table1[[#This Row],[Qty]]")]
    [InlineData("A1*2", "A1*2")]
    public void Qualify_WritesExcelsStoredForm(string formula, string expected)
    {
        var (sheet, _) = CreateSheetWithTable();
        XlsxStructuredReferenceQualifier.Qualify(formula, sheet, 2, 4).Should().Be(expected);
    }

    [Fact]
    public void Qualify_LeavesCellsOutsideTablesAlone()
    {
        var (sheet, _) = CreateSheetWithTable();
        XlsxStructuredReferenceQualifier.Qualify("[@Qty]*2", sheet, 10, 10).Should().Be("[@Qty]*2");
        XlsxStructuredReferenceQualifier.Qualify("Table1[@Qty]*2", sheet, 10, 10)
            .Should().Be("Table1[[#This Row],[Qty]]*2");
    }

    [Fact]
    public void Save_WritesCalculatedColumnFormulasInLongForm()
    {
        var (sheet, workbook) = CreateSheetWithTable();
        sheet.SetFormula(new CellAddress(sheet.Id, 2, 4), "=[@Qty]*2");

        var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        using var archive = new System.IO.Compression.ZipArchive(stream);
        using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        reader.ReadToEnd().Should().Contain("f>Table1[[#This Row],[Qty]]*2</");
    }

    private static (Sheet Sheet, Workbook Workbook) CreateSheetWithTable()
    {
        var workbook = new Workbook("StructuredReferenceQualifierTest");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Item"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Qty"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Price"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 4), new TextValue("Total"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(3));
        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "Table1",
            DisplayName = "Table1",
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 4)),
            HasAutoFilter = true,
            PackagePart = "xl/tables/table1.xml",
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Item"));
        table.Columns.Add(new StructuredTableColumnModel(2, "Qty"));
        table.Columns.Add(new StructuredTableColumnModel(3, "Price"));
        table.Columns.Add(new StructuredTableColumnModel(4, "Total"));
        sheet.StructuredTables.Add(table);
        return (sheet, workbook);
    }
}
