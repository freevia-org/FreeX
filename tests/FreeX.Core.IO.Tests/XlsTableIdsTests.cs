using FluentAssertions;
using FreeX.Core.Model;
using NPOI.POIFS.FileSystem;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Table ids in .xls are unique in the workbook, as Excel keeps them: each sheet's FeatHdr11 record
/// holds the next id for the whole workbook. FreeX made them unique only within each sheet, so a
/// copied sheet, or tables made in FreeX on two sheets, gave two tables the same id.
/// </summary>
public sealed class XlsTableIdsTests
{
    [Fact]
    public void TablesOnTwoSheetsWithTheSameId_GetDifferentIds()
    {
        var workbook = new Workbook("t");
        AddTable(workbook.AddSheet("First"), "First", 1);
        AddTable(workbook.AddSheet("Second"), "Second", 1);

        var saved = Save(workbook);

        TableIds(saved, 0).Should().Equal(1u);
        TableIds(saved, 1).Should().Equal(2u);
        NextIds(saved).Should().Equal(3u, 3u);
        var reloaded = Load(saved);
        reloaded.Sheets.SelectMany(sheet => sheet.StructuredTables).Select(table => (table.Name, table.Id))
            .Should().Equal(("First", 1), ("Second", 2));

        // A save of the reloaded workbook keeps them.
        var again = Save(reloaded);
        TableIds(again, 0).Should().Equal(1u);
        TableIds(again, 1).Should().Equal(2u);
    }

    [Fact]
    public void NewTable_GetsAnIdNoOtherSheetUses()
    {
        var workbook = new Workbook("t");
        AddTable(workbook.AddSheet("First"), "First", 0);
        AddTable(workbook.AddSheet("Second"), "Second", 5);

        var saved = Save(workbook);

        TableIds(saved, 0).Should().Equal(6u);
        TableIds(saved, 1).Should().Equal(5u);
        NextIds(saved).Should().Equal(7u, 7u);
    }

    [Theory]
    [InlineData("formula")]
    [InlineData("value")]
    public void CalculatedColumn_WithAFirstRowChangedByHand_KeepsTheColumnsFormula(string firstRow)
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        string[] headers = ["Item", "Qty", "Total"];
        for (var col = 1u; col <= 3; col++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, col), new TextValue(headers[col - 1]));
        for (var row = 2u; row <= 5; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue("a" + row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
            sheet.SetFormula(new CellAddress(sheet.Id, row, 3), $"B{row}*2");
        }

        // An exception in the first data row, as when it is typed over in Excel.
        if (firstRow == "formula")
            sheet.SetFormula(new CellAddress(sheet.Id, 2, 3), "B2+100");
        else
            sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new NumberValue(7));

        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "T",
            DisplayName = "T",
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 3)),
            HasAutoFilter = true,
            StyleName = "TableStyleMedium2",
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Item"));
        table.Columns.Add(new StructuredTableColumnModel(2, "Qty"));
        table.Columns.Add(new StructuredTableColumnModel(3, "Total") with { CalculatedColumnFormula = "B2*2" });
        sheet.StructuredTables.Add(table);

        Load(Save(workbook)).Sheets[0].StructuredTables.Single().Columns[2].CalculatedColumnFormula
            .Should().Be("B2*2");
    }

    private static void AddTable(Sheet sheet, string name, int id)
    {
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Item"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Qty"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("a"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(1));
        var table = new StructuredTableModel
        {
            Id = id,
            Name = name,
            DisplayName = name,
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2)),
            HasAutoFilter = true,
            StyleName = "TableStyleMedium2",
            ShowRowStripes = true,
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Item"));
        table.Columns.Add(new StructuredTableColumnModel(2, "Qty"));
        sheet.StructuredTables.Add(table);
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    // The idList of each Feature11 record of the sheet.
    private static List<uint> TableIds(byte[] file, int sheet) =>
        Records(file, sheet, 0x0872).Select(data => BitConverter.ToUInt32(data, 39)).ToList();

    // The idListNext of each sheet's FeatHdr11 record.
    private static List<uint> NextIds(byte[] file) =>
        [.. Records(file, 0, 0x0871).Concat(Records(file, 1, 0x0871)).Select(data => BitConverter.ToUInt32(data, 23))];

    private static List<byte[]> Records(byte[] file, int sheet, int sid)
    {
        using var stream = new POIFSFileSystem(new MemoryStream(file)).CreateDocumentInputStream("Workbook");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var data = copy.ToArray();
        var records = new List<byte[]>();
        var sheets = -1;
        for (var offset = 0; offset + 4 <= data.Length;)
        {
            var recordSid = data[offset] | data[offset + 1] << 8;
            var length = data[offset + 2] | data[offset + 3] << 8;
            if (recordSid == 0x809)
                sheets++;
            if (sheets == sheet + 1 && recordSid == sid)
                records.Add(data[(offset + 4)..(offset + 4 + length)]);
            offset += 4 + length;
        }

        return records;
    }
}
