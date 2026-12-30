using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using ModelCellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// .xls COLINFO widths are stored as in .xlsx: 1/256 of a character with the cell padding, so a
/// column 20 wide is stored as 20.71 (5303/256). FreeX wrote and read the shown width, so Excel drew every set
/// column about 3% narrow (20 showed as 19.36), and FreeX read Excel's widths that much wide.
/// Loading also skipped columns past the last cell and the STANDARDWIDTH default. Checked in Excel
/// over COM with Aptos Narrow 11 and Arial 14 workbooks: widths 20, 15 (hidden), 0.5 and a sheet
/// with a default of 12 come back as Excel showed them after a FreeX .xls save.
/// </summary>
public sealed class XlsColumnWidthsAsExcelShowsThemTests
{
    [Theory]
    [InlineData(20.0, 5303)]
    [InlineData(8.43, 2341)]
    [InlineData(0.5, 219)]
    public void ANewXls_StoresTheWidthWithItsPadding(double width, int units)
    {
        var workbook = new Workbook("w");
        var sheet = workbook.AddSheet("S");
        sheet.ColumnWidths[3] = width;

        var target = SaveAndOpen(workbook).GetSheetAt(0);

        target.GetColumnWidth(2).Should().Be(units);
    }

    // DEFCOLWIDTH holds whole characters only; a default of 12 goes in a STANDARDWIDTH record,
    // as Excel writes it. Without one FreeX's own file came back with a default of 13 and every
    // column given its own width. Checked in Excel: the columns show 12.09 wide, as a COLINFO
    // width of 12 does at its DPI, and a .xls Excel made with a default of 12 is read as 12.
    [Fact]
    public void ADefaultThatIsNotWholeCharacters_IsWrittenAsStandardWidth()
    {
        var workbook = new Workbook("w");
        var sheet = workbook.AddSheet("S");
        sheet.DefaultColumnWidth = 12;
        sheet.ColumnWidths[2] = 3;

        var target = (HSSFSheet)SaveAndOpen(workbook).GetSheetAt(0);

        var standardWidth = target.Sheet.FindFirstRecordBySid(0x99).Should().BeOfType<NPOI.HSSF.Record.UnknownRecord>().Subject;
        standardWidth.Serialize().Skip(4).Should().Equal((byte)(LegacyXlsUnits(12) & 0xFF), (byte)(LegacyXlsUnits(12) >> 8));
        target.Sheet.ColumnInfos.FindColumnInfo(0).Should().BeNull();
        target.GetColumnWidth(1).Should().Be(LegacyXlsUnits(3));

        var reloaded = Reload(workbook).GetSheetAt(0);
        reloaded.DefaultColumnWidth.Should().BeApproximately(12, 0.01);
        reloaded.ColumnWidths.Keys.Should().Equal(2);
    }

    [Fact]
    public void ADefaultChangedInAnOpenedXls_ReplacesItsStandardWidth()
    {
        var workbook = new Workbook("w");
        var sheet = workbook.AddSheet("S");
        sheet.DefaultColumnWidth = 12;
        var opened = Reload(workbook);
        opened.GetSheetAt(0).DefaultColumnWidth = 15;

        var reloaded = Reload(opened).GetSheetAt(0);

        reloaded.DefaultColumnWidth.Should().BeApproximately(15, 0.01);
        reloaded.ColumnWidths.Should().BeEmpty();
    }

    private static Workbook Reload(Workbook workbook)
    {
        var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        return new LegacyXlsFileAdapter().Load(stream);
    }

    [Fact]
    public void TheFamiliarDefault_IsLeftToDefColWidth()
    {
        var workbook = new Workbook("w");
        workbook.AddSheet("S");

        var target = (HSSFSheet)SaveAndOpen(workbook).GetSheetAt(0);

        target.DefaultColumnWidth.Should().Be(8);
        target.Sheet.ColumnInfos.FindColumnInfo(0).Should().BeNull();
    }

    [Fact]
    public void Loading_ReadsWidthsAndHiddenColumnsPastTheLastCell()
    {
        var hssf = new HSSFWorkbook();
        var source = hssf.CreateSheet("S");
        source.CreateRow(0).CreateCell(0).SetCellValue("a");
        source.SetColumnWidth(5, 5303);
        source.SetColumnWidth(6, 4023);
        source.SetColumnHidden(6, true);
        using var stream = new MemoryStream();
        hssf.Write(stream);
        stream.Position = 0;

        var sheet = new LegacyXlsFileAdapter().Load(stream).GetSheetAt(0);

        sheet.DefaultColumnWidth.Should().BeApproximately(8.43, 0.005);
        sheet.ColumnWidths[6].Should().BeApproximately(20, 0.001);
        sheet.ColumnWidths[7].Should().BeApproximately(15, 0.001);
        sheet.HiddenCols.Should().Contain(7u);
        sheet.ColumnWidths.Should().NotContainKey(1);
    }

    [Fact]
    public void AnXlsRoundTrip_KeepsTheStoredWidths()
    {
        var workbook = new Workbook("w");
        var sheet = workbook.AddSheet("S");
        sheet.ColumnWidths[3] = 20;
        sheet.ColumnWidths[4] = 15;
        sheet.HiddenCols.Add(4);
        sheet.SetCell(new ModelCellAddress(sheet.Id, 1, 1), new TextValue("a"));
        using var first = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, first);
        first.Position = 0;

        var reloaded = new LegacyXlsFileAdapter().Load(first);
        reloaded.GetSheetAt(0).ColumnWidths[3].Should().BeApproximately(20, 0.001);
        reloaded.GetSheetAt(0).ColumnWidths[4].Should().BeApproximately(15, 0.001);
        reloaded.GetSheetAt(0).HiddenCols.Should().Contain(4u);
        var target = SaveAndOpen(reloaded).GetSheetAt(0);
        target.GetColumnWidth(2).Should().Be(5303);
        target.GetColumnWidth(3).Should().Be(4023);
        target.IsColumnHidden(3).Should().BeTrue();
    }

    private static int LegacyXlsUnits(double width) =>
        (int)Math.Round(ExcelColumnWidthConverter.ColumnWidthToFileWidth(width) * 256);

    private static HSSFWorkbook SaveAndOpen(Workbook workbook)
    {
        var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        return new HSSFWorkbook(stream);
    }
}
