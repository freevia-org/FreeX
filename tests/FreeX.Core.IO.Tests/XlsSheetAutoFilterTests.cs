using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;
using NPOI.POIFS.FileSystem;
using NPOI.SS.Util;
using CellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The sheet AutoFilter in .xls: its criteria were not read, and the filter was not written, so an
/// .xlsx filter saved as .xls was lost and an opened filter could not be cleared in FreeX. The
/// record bytes below are the ones Excel writes (captured over COM) for a filter on A1:E11.
/// </summary>
public sealed class XlsSheetAutoFilterTests
{
    // Excel's records for each kind of criterion, on the filter range A1:E11.
    private const string TwoValues = "9E:00000D000602907D0189020100000602A07C018902010000006E31006E32";
    private const string WildcardAndNotEqual = "9E:000020000602B05401890200000006051056018902010000006E2A006E33";
    private const string BottomTwentyPercent = "9E:0400500A0403000000000000224000000000000000000000";
    private const string GreaterAndLess = "9E:010000000404000000000000004004010000000000002040";

    private const string ThreeValuesAndBlanks =
        "9E:000001000002000000000000284000000000000000000000 " +
        "87E:7E08010000000A000000040000000000000000000000000000000300000000000000080000000000FFFFFFFF00000000000000000000000000000000 " +
        "87F:7F08010000000A000000040006020201000000000000006E31 " +
        "87F:7F08010000000A000000040006020201000000000000006E32 " +
        "87F:7F08010000000A00000004000C020000000000000000";

    private const string AboveAverage =
        "9E:0100010000020000000000002A4000000000000000000000 " +
        "87E:7E08010000000A0000000400010000000000000000000100000001000000000000000A0000000000FFFFFFFF00000000000000000000000000000000 " +
        "87F:7F08010000000A000000040004040000000000001640";

    private const string RedFont =
        "9E:0300010000020000000000002E4000000000000000000000 " +
        "87E:7E08010000000A0000000400030000000000020000000000000000003C3300000000080000000A00FFFFFFFF00000000000000000000000000000000" +
        "FFFF38A0068000048A040000FFFF000002000400140002000000FF0000FF00000000000000000500140002000000FFFFFFFF0000000000000000";

    private const string January =
        "9E:0200010000020000000000002C4000000000000000000000 " +
        "87E:7E08010000000A0000000400020000000000000000001C0000000000000000000000080000000000FFFFFFFF00000000000000000000000000000000";

    // An icon filter (ft 3), which FreeX does not read.
    private const string Icon =
        "9E:0300010000020000000000002E4000000000000000000000 " +
        "87E:7E08010000000A000000040003000000000003000000000000000000000000000000080000000000FFFFFFFF00000000000000000000000000000000";

    [Theory]
    [InlineData(TwoValues, "c0 values n1,n2", "3,4,5,7,8,11")]
    [InlineData(ThreeValuesAndBlanks, "c0 values n1,n2,(blanks)", "3,4,7,8,11")]
    [InlineData(WildcardAndNotEqual, "c0 equal n* and notEqual n3", "3,5,7,11")]
    [InlineData(GreaterAndLess, "c1 greaterThan 2 and lessThan 8", "2,3,9,10,11")]
    [InlineData(BottomTwentyPercent, "c4 bottom 20 percent", "4,5,6,7,8,9,10,11")]
    [InlineData(AboveAverage, "c1 aboveAverage 5.5", "2,3,4,5,6")]
    [InlineData(January, "c2 M1", "2,4,5,7,8,10,11")]
    [InlineData(RedFont, "c3 font FF0000", "3,5,7,9,11")]
    public void ExcelCriteria_AreRead(string records, string expected, string hiddenRows)
    {
        var hidden = hiddenRows.Split(',').Select(uint.Parse).ToArray();
        var sheet = Load(ExcelFile(records, hidden)).Sheets[0];

        sheet.AutoFilter!.Reference.Should().Be("A1:E11");
        sheet.AutoFilter.FilterColumns.Should().ContainSingle().Which.Should().Match<WorksheetAutoFilterColumnModel>(
            column => Describe(column) == expected, Describe(sheet.AutoFilter.FilterColumns[0]));
        sheet.FilterHiddenRows.Should().BeEquivalentTo(hidden);
        sheet.HiddenRows.Should().BeEmpty();
    }

    [Theory]
    [InlineData(TwoValues)]
    [InlineData(ThreeValuesAndBlanks)]
    [InlineData(WildcardAndNotEqual)]
    [InlineData(GreaterAndLess)]
    [InlineData(BottomTwentyPercent)]
    [InlineData(AboveAverage)]
    [InlineData(January)]
    [InlineData(RedFont)]
    public void CriteriaSavedFromTheModel_AreReadBackTheSame(string records)
    {
        var loaded = Load(ExcelFile(records, [3]));
        var expected = Describe(loaded.Sheets[0].AutoFilter!.FilterColumns[0]);

        // A workbook FreeX made: the filter is written from the model alone.
        var workbook = Grid();
        var sheet = workbook.Sheets[0];
        sheet.AutoFilter = new WorksheetAutoFilterModel("A1:E11", null);
        sheet.AutoFilter.FilterColumns.Add(loaded.Sheets[0].AutoFilter!.FilterColumns[0]);
        sheet.FilterHiddenRows.Add(3);

        var saved = Save(workbook);
        var reopened = Load(saved).Sheets[0];
        reopened.AutoFilter!.Reference.Should().Be("A1:E11");
        Describe(reopened.AutoFilter.FilterColumns.Single()).Should().Be(expected);
        reopened.FilterHiddenRows.Should().BeEquivalentTo([3u]);
        FilterDatabase(saved).Should().Equal(("Sheet1", "Sheet1!$A$1:$E$11"));
    }

    [Theory]
    [InlineData(ThreeValuesAndBlanks)]
    [InlineData(AboveAverage)]
    public void NewFilterRecords_AreTheOnesExcelWrites(string records)
    {
        var loaded = Load(ExcelFile(records, [3]));
        var workbook = Grid();
        workbook.Sheets[0].AutoFilter = new WorksheetAutoFilterModel("A1:E11", null);
        workbook.Sheets[0].AutoFilter!.FilterColumns.Add(loaded.Sheets[0].AutoFilter!.FilterColumns[0]);

        // The AutoFilter record before an AutoFilter12 holds no condition; Excel leaves a number in
        // its unused bytes, so only the AutoFilter12 records are compared byte for byte.
        RawFilterRecords(Save(workbook)).Where(record => !record.StartsWith("9E:", StringComparison.Ordinal))
            .Should().Equal(["9B:", "9D:0500", .. records.Split(' ').Where(record => !record.StartsWith("9E:", StringComparison.Ordinal))]);
    }

    [Fact]
    public void UnchangedFilter_KeepsItsRecords()
    {
        var file = ExcelFile(ThreeValuesAndBlanks + " " + Icon, [3, 4]);

        // Excel's records, but for the number Excel leaves in the unused bytes of an AutoFilter
        // record that holds no condition, which NPOI does not keep.
        var before = new List<string> { "9B:", "9D:0500" };
        before.AddRange((ThreeValuesAndBlanks + " " + Icon).Split(' ').Select(record => record.StartsWith("9E:", StringComparison.Ordinal)
            ? record[..7] + "0100" + "0002" + new string('0', 36)
            : record));

        var workbook = Load(file);
        workbook.Sheets[0].SetCell(new CellAddress(workbook.Sheets[0].Id, 20, 1), new NumberValue(1));
        var saved = Save(workbook);

        RawFilterRecords(saved).Should().Equal(before);
        RawFilterRecords(Save(Load(saved))).Should().Equal(before);
    }

    [Fact]
    public void ChangedFilter_KeepsTheCriteriaFreeXCannotRead()
    {
        var file = ExcelFile(TwoValues + " " + Icon, [3, 4]);
        var workbook = Load(file);
        var sheet = workbook.Sheets[0];
        sheet.AutoFilter!.FilterColumns.Should().ContainSingle(column => column.ColumnId == 0);
        sheet.AutoFilter.FilterColumns[0] = sheet.AutoFilter.FilterColumns[0] with { Values = ["n1"] };

        var records = RawFilterRecords(Save(workbook));

        records.Should().Contain(Icon.Split(' ')[1]);
        records.Should().Contain(record => record.StartsWith("9E:000004000602", StringComparison.Ordinal) && record.EndsWith("006E31", StringComparison.Ordinal));
    }

    [Fact]
    public void ValuesFromAnotherLocale_AreKeptAsTheFileHasThem()
    {
        // A file made with a decimal comma and day.month.year dates: "1,5" or "12.02.2026". The
        // values match no cell as FreeX formats it, so the rows stay as the file has them hidden.
        const string records = "9E:00000D00060200000000030100000602000000000A01000000312C350031322E30322E32303236";
        var workbook = Load(ExcelFile(records, [3, 4, 5]));
        var sheet = workbook.Sheets[0];

        Describe(sheet.AutoFilter!.FilterColumns.Single()).Should().Be("c0 values 1,5,12.02.2026");
        sheet.FilterHiddenRows.Should().BeEquivalentTo([3u, 4u, 5u]);

        sheet.SetCell(new CellAddress(sheet.Id, 20, 1), new NumberValue(1));
        var saved = Save(workbook);
        RawFilterRecords(saved).Should().Contain(record => record.StartsWith("9E:", StringComparison.Ordinal) && record.EndsWith("00312C350031322E30322E32303236", StringComparison.Ordinal));
        Load(saved).Sheets[0].FilterHiddenRows.Should().BeEquivalentTo([3u, 4u, 5u]);
    }

    [Fact]
    public void FilterChangeUndoneBeforeTheSave_SavesTheFilterAsItWas()
    {
        // Both saves are of an edited workbook: a save with no edits keeps the file's own bytes.
        var file = ExcelFile(TwoValues, [3, 4, 5, 7, 8, 11]);
        var edited = Load(file);
        edited.Sheets[0].SetCell(new CellAddress(edited.Sheets[0].Id, 20, 1), new NumberValue(1));
        var before = RawFilterRecords(Save(edited));
        var workbook = Load(file);
        var sheet = workbook.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 20, 1), new NumberValue(1));
        var hidden = sheet.FilterHiddenRows.Order().ToList();

        var change = new FilterCommand(sheet.Id, GridRange.Parse("A1:E11", sheet.Id), 0, ["n3"]);
        change.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        RawFilterRecords(Save(workbook)).Should().NotEqual(before);
        change.Revert(new TestCommandContext(workbook));

        sheet.FilterHiddenRows.Order().Should().Equal(hidden);
        RawFilterRecords(Save(workbook)).Should().Equal(before);
    }

    [Fact]
    public void RemovedFilter_RemovesItsRecordsAndRange()
    {
        var workbook = Load(ExcelFile(TwoValues, [3]));
        workbook.Sheets[0].AutoFilter = null;
        workbook.Sheets[0].FilterHiddenRows.Clear();

        var saved = Save(workbook);

        RawFilterRecords(saved).Should().BeEmpty();
        FilterDatabase(saved).Should().BeEmpty();
        Load(saved).Sheets[0].AutoFilter.Should().BeNull();
    }

    [Fact]
    public void MovedFilter_UpdatesItsRange()
    {
        var workbook = Load(ExcelFile(ThreeValuesAndBlanks, [3]));
        workbook.Sheets[0].AutoFilter = workbook.Sheets[0].AutoFilter! with { Reference = "A3:E13" };

        var saved = Save(workbook);

        FilterDatabase(saved).Should().Equal(("Sheet1", "Sheet1!$A$3:$E$13"));
        RawFilterRecords(saved).Should().Contain(record => record.StartsWith("87F:7F0801000200", StringComparison.Ordinal) && record.Contains("0C000000040006020201", StringComparison.Ordinal));
    }

    [Fact]
    public void FiltersOnSeveralSheets_EachKeepTheirOwn()
    {
        var workbook = Grid();
        var second = workbook.AddSheet("Second");
        for (var row = 1u; row <= 11; row++)
            second.SetCell(new CellAddress(second.Id, row, 2), new NumberValue(row));
        workbook.Sheets[0].AutoFilter = new WorksheetAutoFilterModel("A1:E11", null);
        second.AutoFilter = new WorksheetAutoFilterModel("B1:B11", null);
        second.AutoFilter.FilterColumns.Add(Column(0) with
        {
            CustomFilters = [new WorksheetAutoFilterCustomFilterModel("greaterThan", "5")],
        });
        second.FilterHiddenRows.UnionWith([2u, 3u, 4u, 5u, 6u]);

        var saved = Save(workbook);

        FilterDatabase(saved).Should().BeEquivalentTo([("Sheet1", "Sheet1!$A$1:$E$11"), ("Second", "Second!$B$1:$B$11")]);
        var reopened = Load(saved);
        reopened.Sheets[0].AutoFilter!.FilterColumns.Should().BeEmpty();
        Describe(reopened.Sheets[1].AutoFilter!.FilterColumns.Single()).Should().Be("c0 greaterThan 5");
        reopened.Sheets[1].FilterHiddenRows.Should().BeEquivalentTo([2u, 3u, 4u, 5u, 6u]);
    }

    [Fact]
    public void RowHiddenByHandInAFilteredRange_IsShownWhenTheFilterIsRemoved_AsInExcel()
    {
        // Row 4 passes the filter but was hidden by hand; row 13 is below the range.
        var workbook = Load(ExcelFile(TwoValues, [3, 4, 5, 7, 8, 11, 13]));
        var sheet = workbook.Sheets[0];
        sheet.HiddenRows.Should().BeEquivalentTo([13u]);

        new ToggleWorksheetAutoFilterCommand(sheet.Id, GridRange.Parse("A1:E11", sheet.Id))
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        sheet.AutoFilter.Should().BeNull();
        sheet.FilterHiddenRows.Should().BeEmpty();
        sheet.HiddenRows.Should().BeEquivalentTo([13u]);
    }

    [Fact]
    public void CriteriaTheFormatCannotHold_AreReportedAndTheirRowsStayHidden()
    {
        var workbook = Grid();
        var sheet = workbook.Sheets[0];
        sheet.AutoFilter = new WorksheetAutoFilterModel("A1:E11", null);
        sheet.AutoFilter.FilterColumns.Add(Column(2) with
        {
            DateGroups = [new WorksheetAutoFilterDateGroupItemModel(Year: 2026, Month: 3)],
        });
        sheet.FilterHiddenRows.Add(5);

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);

        result.Warnings.Should().ContainSingle(warning => warning.Contains("date group filter on column C", StringComparison.Ordinal));
        result.Warnings.Should().NotContain(warning => warning.Contains("cannot yet save a sheet filter", StringComparison.Ordinal));
        var reopened = Load(stream.ToArray()).Sheets[0];
        reopened.AutoFilter!.Reference.Should().Be("A1:E11");
        reopened.HiddenRows.Should().BeEquivalentTo([5u]);
    }

    private static WorksheetAutoFilterColumnModel Column(int id) =>
        new(id, [], false, [], false, null, null, null, null, null, null, [], null, [], null);

    private static string Describe(WorksheetAutoFilterColumnModel column)
    {
        var text = $"c{column.ColumnId}";
        if (column.Values.Count > 0 || column.IncludeBlank)
            text += " values " + string.Join(",", column.Values.Concat(column.IncludeBlank ? ["(blanks)"] : []));
        if (column.CustomFilters.Count > 0)
            text += " " + string.Join(column.CustomFiltersAnd ? " and " : " or ", column.CustomFilters.Select(filter => $"{filter.Operator} {filter.Value}"));
        if (column.Top10 is { } top10)
            text += $" {(top10.Top ? "top" : "bottom")} {top10.Value}{(top10.Percent ? " percent" : "")}";
        if (column.DynamicFilter is { } dynamic)
            text += $" {dynamic.Type}{(dynamic.Value is { } value ? " " + value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "")}";
        if (column.ColorFilter is { Color: { } color } colorFilter)
            text += $" {(colorFilter.CellColor ? "fill" : "font")} {color.R:X2}{color.G:X2}{color.B:X2}";
        return text;
    }

    private static Workbook Grid()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        for (var row = 1u; row <= 11; row++)
        {
            for (var col = 1u; col <= 5; col++)
                sheet.SetCell(new CellAddress(sheet.Id, row, col), row == 1 ? (ScalarValue)new TextValue("h" + col) : new NumberValue(row * 10 + col));
        }

        return workbook;
    }

    // A file as Excel writes it: the _FilterDatabase name, the AutoFilterInfo record and the given
    // filter records, with the given rows hidden.
    private static byte[] ExcelFile(string records, uint[] hiddenRows)
    {
        var workbook = new HSSFWorkbook();
        var sheet = (HSSFSheet)workbook.CreateSheet("Sheet1");
        for (var row = 0; row < 13; row++)
        {
            var cells = sheet.CreateRow(row);
            cells.CreateCell(0).SetCellValue(row == 0 ? "Name" : "n" + (row + 1) % 4);
            for (var col = 1; col < 5; col++)
            {
                if (row == 0)
                    cells.CreateCell(col).SetCellValue("h" + col);
                else
                    cells.CreateCell(col).SetCellValue(row);
            }

            cells.ZeroHeight = hiddenRows.Contains((uint)row + 1);
        }

        sheet.SetAutoFilter(new CellRangeAddress(0, 10, 0, 4));
        var list = sheet.Sheet.Records;
        list.RemoveAll(record => record is DrawingRecord or ObjRecord || record.GetType().Name == "EscherAggregate");
        var at = list.FindIndex(record => record is NPOI.HSSF.Record.Record { Sid: 0x9D });
        list.Insert(at, new UnknownRecord(0x9B, []));
        foreach (var record in records.Split(' ', StringSplitOptions.RemoveEmptyEntries).Reverse())
        {
            var parts = record.Split(':');
            list.Insert(at + 2, new UnknownRecord(Convert.ToInt32(parts[0], 16), Convert.FromHexString(parts[1])));
        }

        using var stream = new MemoryStream();
        workbook.Write(stream);
        return stream.ToArray();
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static byte[] Resave(byte[] file) => Save(Load(file));

    private static List<(string Sheet, string RefersTo)> FilterDatabase(byte[] file)
    {
        var workbook = new HSSFWorkbook(new MemoryStream(file));
        var names = new List<(string, string)>();
        for (var index = 0; index < workbook.NumberOfNames; index++)
        {
            var name = workbook.GetNameAt(index);
            if (name.NameName == "_FilterDatabase" && name.RefersToFormula is { } refersTo && !refersTo.Contains('#', StringComparison.Ordinal))
                names.Add((workbook.GetSheetName(name.SheetIndex), refersTo));
        }

        return names;
    }

    // The sheet filter records of the first sheet as they are in the file, as "SID:hex".
    private static List<string> RawFilterRecords(byte[] file)
    {
        using var stream = new POIFSFileSystem(new MemoryStream(file)).CreateDocumentInputStream("Workbook");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var data = copy.ToArray();
        var records = new List<string>();
        var sheets = 0;
        for (var offset = 0; offset + 4 <= data.Length;)
        {
            var sid = data[offset] | data[offset + 1] << 8;
            var length = data[offset + 2] | data[offset + 3] << 8;
            if (sid == 0x809)
                sheets++;
            if (sheets == 2 && sid is 0x9B or 0x9D or 0x9E or 0x87E or 0x87F)
                records.Add($"{sid:X}:{Convert.ToHexString(data, offset + 4, length)}");
            if (sheets == 2 && sid == 0x0A)
                break;
            offset += 4 + length;
        }

        return records;
    }
}
