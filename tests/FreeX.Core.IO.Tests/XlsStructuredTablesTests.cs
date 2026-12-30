using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Tables in the Excel 97-2003 format. The records below are the ones Excel wrote (checked over
/// COM) for a table Sales on A1:C5 with a header row, a totals row summing Qty and Total, style
/// TableStyleMedium9 with row stripes, and a filter on Qty greater than 1. Before this, FreeX showed
/// no table from an .xls, and an .xlsx table saved as .xls was lost.
/// </summary>
public sealed class XlsStructuredTablesTests
{
    private const string ExcelFeatHdr11 = "710800000000000000000000050001FFFFFFFFFFFFFFFF020000000000";
    private const string ExcelFeature11 = "7208010000000400000002000500000000000001000000000000000000040000000200000000000100000001000000010000000400000040000000097800004608DF00000000000000000000000000000000000000000000000000000000000000000005000053616C65730300010000310100000000000000000000000000000000000000FFFFFFFF0100000000000000FFFFFFFF010000310400004E616D6500000000FFFF0200000000000000000000000600000000000000FFFFFFFF0100000000000000FFFFFFFF0100003203000051747918000000FFFF000000000404000000000000F03F000000000000000000000300000000000000000000000600000000000000FFFFFFFF0108000000000000FFFFFFFF01000033050000546F74616C00000000FFFF";
    private const string ExcelList12BlockLevel = "77080000000000000000000000000100000000000000FFFFFFFF00000000FFFFFFFF00000000FFFFFFFF000000000000000000000000";
    private const string ExcelList12Style = "77080000000000000000000001000100000044001100005461626C655374796C654D656469756D39";
    private const string ExcelList12DisplayName = "77080000000000000000000002000100000005000053616C6573000000";

    [Fact]
    public void ExcelTable_LoadsWithItsNameColumnsTotalsAndStyle()
    {
        var workbook = Load(ExcelMadeFile());

        var table = workbook.Sheets[0].StructuredTables.Should().ContainSingle().Subject;
        table.Id.Should().Be(1);
        table.Name.Should().Be("Sales");
        table.DisplayName.Should().Be("Sales");
        table.Range.ToString().Should().Be("A1:C5");
        table.HeaderRowCount.Should().BeNull();
        table.TotalsRowShown.Should().BeTrue();
        table.HasAutoFilter.Should().BeTrue();
        table.StyleName.Should().Be("TableStyleMedium9");
        table.ShowRowStripes.Should().BeTrue();
        table.ShowColumnStripes.Should().BeFalse();
        table.Columns.Select(column => (column.Id, column.Name, column.TotalsRowFunction))
            .Should().Equal((1, "Name", null), (2, "Qty", "sum"), (3, "Total", "sum"));
    }

    [Fact]
    public void ExcelTable_KeepsItsRecordsExactlyWhenTheTableIsUnchanged()
    {
        var workbook = Load(ExcelMadeFile());
        workbook.Sheets[0].SetCell(new CellAddress(workbook.Sheets[0].Id, 2, 2), new NumberValue(5));

        var saved = Save(workbook);

        // The filter criteria live in these records; FreeX does not model them.
        Records(saved, 0x0872).Should().ContainSingle().Which.Should().Equal(Convert.FromHexString(ExcelFeature11));
        Records(saved, 0x0877).Should().HaveCount(3);
        Records(saved, 0x0871).Should().ContainSingle();
    }

    [Fact]
    public void ChangedTable_IsWrittenAgainAsExcelWritesIt()
    {
        var workbook = Load(ExcelMadeFile());
        var sheet = workbook.Sheets[0];
        var loaded = sheet.StructuredTables[0];
        var renamed = new StructuredTableModel
        {
            Id = loaded.Id,
            Name = "Orders",
            DisplayName = "Orders",
            Range = loaded.Range,
            HasAutoFilter = true,
            TotalsRowShown = true,
            TotalsRowCount = 1,
            StyleName = "TableStyleMedium9",
            ShowRowStripes = true,
        };
        renamed.Columns.AddRange(loaded.Columns);
        sheet.StructuredTables[0] = renamed;

        var saved = Save(workbook);

        // Excel's own bytes, with the new name and no filter criteria in the Qty column.
        var expected = Convert.FromHexString(ExcelFeature11.Replace("0500005361 6C6573".Replace(" ", ""), "0600004F7264657273", StringComparison.Ordinal));
        var qtyCriteria = Convert.FromHexString("180000 00FFFF 000000000404000000000000F03F00000000000000000000".Replace(" ", ""));
        var at = expected.AsSpan().IndexOf(qtyCriteria);
        at.Should().BePositive();
        expected = [.. expected[..at], .. Convert.FromHexString("00000000FFFF"), .. expected[(at + qtyCriteria.Length)..]];
        // With no criteria the filter is not applied (fApplyAutoFilter). Total stays a calculated
        // column (fAutoCreateCalcCol): its formula is read from its first data row.
        ReplaceOnce(ref expected, "097800004608DF00", "097800004600DF00");
        Records(saved, 0x0872).Should().ContainSingle().Which.Should().Equal(expected);
        Records(saved, 0x0877).Select(Convert.ToHexString).Should().Equal(
            ExcelList12BlockLevel,
            ExcelList12Style,
            ExcelList12DisplayName.Replace("0500005361 6C6573".Replace(" ", ""), "0600004F7264657273", StringComparison.Ordinal));

        var reloaded = Load(saved).Sheets[0].StructuredTables.Should().ContainSingle().Subject;
        reloaded.Name.Should().Be("Orders");
        reloaded.Range.ToString().Should().Be("A1:C5");
        reloaded.Columns[2].CalculatedColumnFormula.Should().Be("B2*2");
    }

    [Fact]
    public void NewTable_IsSavedAndReloaded()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new TextValue("Region"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new TextValue("Sales"));
        var table = new StructuredTableModel
        {
            Id = 4,
            Name = "Regions",
            DisplayName = "Regions",
            Range = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 6, 3)),
            HasAutoFilter = true,
            TotalsRowShown = true,
            TotalsRowCount = 1,
            StyleName = "TableStyleLight2",
            ShowFirstColumn = true,
            ShowColumnStripes = true,
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Region", TotalsRowLabel: "Total"));
        table.Columns.Add(new StructuredTableColumnModel(2, "Sales", TotalsRowFunction: "average"));
        sheet.StructuredTables.Add(table);

        var saved = Save(workbook);

        Records(saved, 0x0871).Should().ContainSingle();
        var reloaded = Load(saved).Sheets[0].StructuredTables.Should().ContainSingle().Subject;
        reloaded.Id.Should().Be(4);
        reloaded.Name.Should().Be("Regions");
        reloaded.Range.ToString().Should().Be("B2:C6");
        reloaded.TotalsRowShown.Should().BeTrue();
        reloaded.HasAutoFilter.Should().BeTrue();
        reloaded.StyleName.Should().Be("TableStyleLight2");
        reloaded.ShowFirstColumn.Should().BeTrue();
        reloaded.ShowRowStripes.Should().BeFalse();
        reloaded.ShowColumnStripes.Should().BeTrue();
        reloaded.Columns.Select(column => (column.Id, column.Name, column.TotalsRowFunction, column.TotalsRowLabel))
            .Should().Equal((1, "Region", null, "Total"), (2, "Sales", "average", null));
    }

    [Fact]
    public void DeletedTable_IsRemovedFromTheFile()
    {
        var workbook = Load(ExcelMadeFile());
        workbook.Sheets[0].StructuredTables.Clear();

        var saved = Save(workbook);

        Records(saved, 0x0871).Should().BeEmpty();
        Records(saved, 0x0872).Should().BeEmpty();
        Records(saved, 0x0877).Should().BeEmpty();
        Load(saved).Sheets[0].StructuredTables.Should().BeEmpty();
    }

    [Fact]
    public void TableBeyondTheGrid_IsNotWrittenAndIsReported()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "Wide",
            DisplayName = "Wide",
            Range = new GridRange(new CellAddress(sheet.Id, 1, 300), new CellAddress(sheet.Id, 3, 300)),
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "A"));
        sheet.StructuredTables.Add(table);

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);

        result.Warnings.Should().Contain(warning => warning.Contains("1 table is beyond row 65,536 or column IV", StringComparison.Ordinal));
        Records(stream.ToArray(), 0x0872).Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FilteredTable_ChangedInFreeX_IsSavedWithoutAWarning(bool renamed)
    {
        // A rewritten table is written with its filter criteria (see XlsTableFilterTests), so
        // nothing is lost and there is nothing to warn about.
        var workbook = Load(ExcelMadeFile());
        var sheet = workbook.Sheets[0];
        sheet.StructuredTables[0].HasAutoFilter.Should().BeTrue();
        sheet.HiddenRows.Add(3);
        if (renamed)
        {
            var loaded = sheet.StructuredTables[0];
            var table = new StructuredTableModel
            {
                Id = loaded.Id,
                Name = "Renamed",
                DisplayName = "Renamed",
                Range = loaded.Range,
                HasAutoFilter = true,
                TotalsRowShown = loaded.TotalsRowShown,
                TotalsRowCount = loaded.TotalsRowCount,
                StyleName = loaded.StyleName,
                ShowRowStripes = loaded.ShowRowStripes,
            };
            table.Columns.AddRange(loaded.Columns);
            sheet.StructuredTables[0] = table;
        }

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);

        result.Warnings.Should().NotContain(warning => warning.Contains("table filter", StringComparison.Ordinal));
    }

    private static byte[] ExcelMadeFile()
    {
        var hssf = new HSSFWorkbook();
        var sheet = (HSSFSheet)hssf.CreateSheet("Sheet1");
        string[][] rows = [["Name", "Qty", "Total"], ["a", "1", "2"], ["b", "2", "4"], ["c", "3", "6"]];
        for (var row = 0; row < rows.Length; row++)
        {
            var cells = sheet.CreateRow(row);
            for (var col = 0; col < 3; col++)
            {
                if (row > 0 && col == 2)
                    cells.CreateCell(col).SetCellFormula($"B{row + 1}*2");
                else if (row > 0 && col > 0)
                    cells.CreateCell(col).SetCellValue(double.Parse(rows[row][col], System.Globalization.CultureInfo.InvariantCulture));
                else
                    cells.CreateCell(col).SetCellValue(rows[row][col]);
            }
        }

        var records = sheet.Sheet.Records;
        var at = records.FindLastIndex(record => record is EOFRecord);
        records.InsertRange(at, new[] { ExcelFeatHdr11, ExcelFeature11, ExcelList12BlockLevel, ExcelList12Style, ExcelList12DisplayName }
            .Select(hex => (RecordBase)new UnknownRecord(BitConverter.ToInt16(Convert.FromHexString(hex), 0), Convert.FromHexString(hex))));
        using var stream = new MemoryStream();
        hssf.Write(stream);
        return stream.ToArray();
    }

    private static void ReplaceOnce(ref byte[] bytes, string from, string to)
    {
        var hex = Convert.ToHexString(bytes);
        var at = hex.IndexOf(from, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0).And.Match(index => index % 2 == 0);
        hex.IndexOf(from, at + 1, StringComparison.Ordinal).Should().Be(-1);
        bytes = Convert.FromHexString(hex[..at] + to + hex[(at + from.Length)..]);
    }

    private static Workbook Load(byte[] bytes) => new LegacyXlsFileAdapter().Load(new MemoryStream(bytes));

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static List<byte[]> Records(byte[] file, int sid)
    {
        var hssf = new HSSFWorkbook(new MemoryStream(file));
        return ((HSSFSheet)hssf.GetSheetAt(0)).Sheet.Records
            .OfType<UnknownRecord>()
            .Where(record => record.Sid == sid)
            .Select(record => (byte[])LegacyXlsFileAdapter.UnknownRecordRawDataField!.GetValue(record)!)
            .ToList();
    }
}
