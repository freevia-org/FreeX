using FluentAssertions;
using FreeX.Core.Model;
using NPOI.POIFS.FileSystem;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A table's filter criteria in .xls: they were neither read nor written, so a table's filter was
/// lost when an .xlsx was saved as .xls, or when an opened table was changed. The expected bytes are
/// the ones Excel writes (captured over COM) for a table T on A1:C11 with columns Name, Qty, Col.
/// </summary>
public sealed class XlsTableFilterTests
{
    public static TheoryData<string, StructuredTableFilterColumnModel, string> Kinds => new()
    {
        { "n1 or n2", Filter(0, values: ["n1", "n2"]), "c0 values n1,n2" },
        { "three values", Filter(0, values: ["n0", "n1", "n2"]), "c0 values n0,n1,n2" },
        {
            ">2 and <8",
            Filter(1, custom: [new StructuredTableCustomFilterModel("greaterThan", "2"), new StructuredTableCustomFilterModel("lessThan", "8")]),
            "c1 greaterThan 2 and lessThan 8"
        },
        { "top 3", Filter(1, native: ["<top10 val=\"3\" filterVal=\"8\" xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" />"]), "c1 top 3" },
        { "above average", Filter(1) with { DynamicFilter = new WorksheetAutoFilterDynamicFilterModel("aboveAverage", 5.5) }, "c1 aboveAverage" },
        { "red fill", Filter(2) with { ColorFilter = new WorksheetAutoFilterColorFilterModel(CellColor: true, Color: new CellColor(255, 0, 0)) }, "c2 fill FF0000" },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void TableFilter_IsSavedAndReadBack(string kind, StructuredTableFilterColumnModel filter, string expected)
    {
        var workbook = TableWorkbook(filter, hiddenRows: [3, 7]);

        var reloaded = Load(Save(workbook)).Sheets[0];

        Describe(reloaded.StructuredTables.Single().FilterColumns.Should().ContainSingle().Subject).Should().Be(expected, kind);
        reloaded.FilterHiddenRows.Should().BeEquivalentTo([3u, 7u]);
        reloaded.HiddenRows.Should().BeEmpty();
    }

    [Theory]
    // The column's AutoFilter data in its field of the Feature11 record, as Excel writes it.
    [InlineData(">2 and <8", "18000000FFFF000020000404000000000000004004010000000000002040")]
    [InlineData("top 3", "18000000FFFF0000B0010406000000000000204000000000000000000000")]
    public void FieldCriteria_AreTheOnesExcelWrites(string kind, string fieldBytes)
    {
        var filter = (StructuredTableFilterColumnModel)Kinds.Single(row => (string)row[0] == kind)[1];

        Records(Save(TableWorkbook(filter, [3])), 0x0872).Should().ContainSingle().Which.Should().Contain(fieldBytes);
    }

    [Fact]
    public void ListAndAverageCriteria_AreInAutoFilter12RecordsAsExcelWritesThem()
    {
        var list = Save(TableWorkbook(Filter(0, values: ["n0", "n1", "n2"]), [3]));
        Records(list, 0x087E).Should().Equal(
            "7E08010000000A0000000200000000000000000000000000000003000000000000000000000000000700000000000000000000000000000000000000");
        Records(list, 0x087F).Should().Equal(
            "7F08010000000A000000020006020201000000000000006E30",
            "7F08010000000A000000020006020201000000000000006E31",
            "7F08010000000A000000020006020201000000000000006E32");
        Records(list, 0x0872).Single().Should().Contain("4E616D6518000000FFFF000000000002");

        var above = Save(TableWorkbook(Filter(1) with { DynamicFilter = new WorksheetAutoFilterDynamicFilterModel("aboveAverage", 5.5) }, [3]));
        Records(above, 0x087E).Should().Equal(
            "7E08010000000A0000000200010000000000000000000100000001000000000000000000000000000700000000000000000000000000000000000000");
        Records(above, 0x087F).Should().Equal("7F08010000000A000000020004040000000000001640");
    }

    [Fact]
    public void ChangedTable_KeepsItsFilter()
    {
        var workbook = Load(Save(TableWorkbook(Filter(0, values: ["n1", "n2"]), [3, 7])));
        var table = workbook.Sheets[0].StructuredTables.Single();
        Rename(workbook.Sheets[0], table);

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);

        result.Warnings.Should().NotContain(warning => warning.Contains("table filter", StringComparison.Ordinal));
        var reloaded = Load(stream.ToArray()).Sheets[0].StructuredTables.Single();
        reloaded.Name.Should().Be("Renamed");
        Describe(reloaded.FilterColumns.Single()).Should().Be("c0 values n1,n2");
    }

    [Fact]
    public void ChangedTable_KeepsCriteriaFreeXCannotRead()
    {
        var saved = Save(TableWorkbook(Filter(0, values: ["n1", "n2"]), [3, 7]));
        // An icon filter on column C, which FreeX does not read.
        var icon = "7E08010000000A0000000200020000000000030000000000000000000000000000000000000000000700000000000000000000000000000000000000";
        var withIcon = InsertAfterBlockLevelList(saved, icon);
        var workbook = Load(withIcon);
        var table = workbook.Sheets[0].StructuredTables.Single();
        table.FilterColumns.Should().ContainSingle();
        Rename(workbook.Sheets[0], table);

        Records(Save(workbook), 0x087E).Should().Equal(icon);
    }

    [Fact]
    public void CriteriaFreeXCannotRead_AreReportedWhenTheTableRangeChanges()
    {
        var saved = Save(TableWorkbook(Filter(0, values: ["n1", "n2"]), [3, 7]));
        var icon = "7E08010000000A0000000200020000000000030000000000000000000000000000000000000000000700000000000000000000000000000000000000";
        var workbook = Load(InsertAfterBlockLevelList(saved, icon));
        var sheet = workbook.Sheets[0];
        var table = sheet.StructuredTables.Single();
        // The table grows by a row, as a row added below it does.
        var grown = new StructuredTableModel
        {
            Id = table.Id,
            Name = table.Name,
            DisplayName = table.DisplayName,
            Range = new GridRange(table.Range.Start, new CellAddress(sheet.Id, 12, 3)),
            HasAutoFilter = true,
            StyleName = table.StyleName,
        };
        grown.Columns.AddRange(table.Columns);
        grown.FilterColumns.AddRange(table.FilterColumns);
        sheet.StructuredTables[0] = grown;

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);

        result.Warnings.Should().ContainSingle(warning => warning.Contains("1 table filter use", StringComparison.Ordinal));
        Records(stream.ToArray(), 0x087E).Should().NotContain(icon);
    }

    [Fact]
    public void CriteriaTheFormatCannotHold_AreReported()
    {
        var workbook = TableWorkbook(Filter(2) with { DateGroups = [new WorksheetAutoFilterDateGroupItemModel(Year: 2026, Month: 3)] }, [3]);

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);

        result.Warnings.Should().ContainSingle(warning => warning.Contains("1 table filter use", StringComparison.Ordinal));
        var reloaded = Load(stream.ToArray()).Sheets[0];
        reloaded.StructuredTables.Single().FilterColumns.Should().BeEmpty();
        reloaded.HiddenRows.Should().BeEquivalentTo([3u]);
    }

    private static void Rename(Sheet sheet, StructuredTableModel table)
    {
        var renamed = new StructuredTableModel
        {
            Id = table.Id,
            Name = "Renamed",
            DisplayName = "Renamed",
            Range = table.Range,
            HasAutoFilter = table.HasAutoFilter,
            StyleName = table.StyleName,
            ShowRowStripes = table.ShowRowStripes,
        };
        renamed.Columns.AddRange(table.Columns);
        renamed.FilterColumns.AddRange(table.FilterColumns);
        sheet.StructuredTables[sheet.StructuredTables.IndexOf(table)] = renamed;
    }

    private static StructuredTableFilterColumnModel Filter(
        int column,
        IReadOnlyList<string>? values = null,
        IReadOnlyList<StructuredTableCustomFilterModel>? custom = null,
        IReadOnlyList<string>? native = null) =>
        new(column, values ?? [], false, custom ?? [], custom is { Count: > 1 }, null, native ?? []);

    private static Workbook TableWorkbook(StructuredTableFilterColumnModel filter, uint[] hiddenRows)
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        string[] headers = ["Name", "Qty", "Col"];
        for (var col = 1u; col <= 3; col++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, col), new TextValue(headers[col - 1]));
        for (var row = 2u; row <= 11; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue("n" + row % 4));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row - 1));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row));
        }

        var table = new StructuredTableModel
        {
            Id = 7,
            Name = "T",
            DisplayName = "T",
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 11, 3)),
            HasAutoFilter = true,
            StyleName = "TableStyleMedium2",
            ShowRowStripes = true,
        };
        for (var col = 1; col <= 3; col++)
            table.Columns.Add(new StructuredTableColumnModel(col, headers[col - 1]));
        table.FilterColumns.Add(filter);
        sheet.StructuredTables.Add(table);
        sheet.FilterHiddenRows.UnionWith(hiddenRows);
        return workbook;
    }

    private static string Describe(StructuredTableFilterColumnModel column)
    {
        var text = $"c{column.ColumnId}";
        if (column.Values.Count > 0)
            text += " values " + string.Join(",", column.Values);
        if (column.CustomFilters.Count > 0)
            text += " " + string.Join(column.CustomFiltersAnd ? " and " : " or ", column.CustomFilters.Select(filter => $"{filter.Operator} {filter.Value}"));
        if (column.NativeFilterXmls.Any(xml => xml.Contains("top10", StringComparison.Ordinal) && xml.Contains("val=\"3\"", StringComparison.Ordinal)))
            text += " top 3";
        if (column.DynamicFilter is { } dynamic)
            text += " " + dynamic.Type;
        if (column.ColorFilter is { Color: { } color } colorFilter)
            text += $" {(colorFilter.CellColor ? "fill" : "font")} {color.R:X2}{color.G:X2}{color.B:X2}";
        return text;
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static byte[] WorkbookStream(byte[] file)
    {
        using var stream = new POIFSFileSystem(new MemoryStream(file)).CreateDocumentInputStream("Workbook");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    // The data of the given records in the first sheet, as hex.
    private static List<string> Records(byte[] file, int sid)
    {
        var data = WorkbookStream(file);
        var records = new List<string>();
        var sheets = 0;
        for (var offset = 0; offset + 4 <= data.Length;)
        {
            var recordSid = data[offset] | data[offset + 1] << 8;
            var length = data[offset + 2] | data[offset + 3] << 8;
            if (recordSid == 0x809)
                sheets++;
            if (sheets == 2 && recordSid == sid)
                records.Add(Convert.ToHexString(data, offset + 4, length));
            offset += 4 + length;
        }

        return records;
    }

    // The file with an AutoFilter12 record added after the table's block-level List12 record.
    private static byte[] InsertAfterBlockLevelList(byte[] file, string autoFilter12)
    {
        var workbook = new NPOI.HSSF.UserModel.HSSFWorkbook(new MemoryStream(file));
        var records = ((NPOI.HSSF.UserModel.HSSFSheet)workbook.GetSheetAt(0)).Sheet.Records;
        var at = records.FindIndex(record => record is NPOI.HSSF.Record.UnknownRecord { Sid: 0x0877 });
        records.Insert(at + 1, new NPOI.HSSF.Record.UnknownRecord(0x087E, Convert.FromHexString(autoFilter12)));
        using var stream = new MemoryStream();
        workbook.Write(stream);
        return stream.ToArray();
    }
}
