using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A default column width a whole number of characters gives (an .xls DEFCOLWIDTH of 10 is shown as
/// 80 px, 10.71) is saved as that number. It was rounded to 11 in .xls, with a STANDARDWIDTH that
/// Excel showed as 63pt, and written to .xlsx as defaultColWidth, which Excel sizes by its own font
/// metrics, also 63pt. Excel shows the original at 60pt; checked in Excel.
/// </summary>
public sealed class WholeDefaultColumnWidthTests
{
    private static Workbook Build(double characters)
    {
        var workbook = new Workbook("Widths");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.DefaultColumnWidth = LegacyXlsFileAdapter.FromBiffDefaultColumnWidth(characters);
        return workbook;
    }

    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(12)]
    public void AWholeDefault_IsFoundFromTheWidthExcelShows(int characters) =>
        LegacyXlsFileAdapter.WholeDefaultColumnWidth(LegacyXlsFileAdapter.FromBiffDefaultColumnWidth(characters)).Should().Be(characters);

    [Fact]
    public void AnotherDefault_IsNotWhole() =>
        LegacyXlsFileAdapter.WholeDefaultColumnWidth(12).Should().BeNull();

    [Fact]
    public void AnXlsSave_WritesTheWholeDefaultWithoutStandardWidth()
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(Build(10), stream);

        var hssf = new NPOI.HSSF.UserModel.HSSFWorkbook(new MemoryStream(stream.ToArray()));
        var sheet = (NPOI.HSSF.UserModel.HSSFSheet)hssf.GetSheetAt(0);
        sheet.DefaultColumnWidth.Should().Be(10);
        sheet.Sheet.FindFirstRecordBySid(0x99).Should().BeNull();
        new LegacyXlsFileAdapter().Load(new MemoryStream(stream.ToArray())).Sheets[0].DefaultColumnWidth
            .Should().BeApproximately(LegacyXlsFileAdapter.FromBiffDefaultColumnWidth(10), 0.005);
    }

    [Fact]
    public void AnXlsxSave_WritesTheWholeDefaultAsBaseColWidth()
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(Build(10), stream);

        using (var archive = new ZipArchive(new MemoryStream(stream.ToArray())))
        {
            using var entry = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            var format = XDocument.Load(entry).Descendants().Single(e => e.Name.LocalName == "sheetFormatPr");
            ((string?)format.Attribute("baseColWidth")).Should().Be("10");
            format.Attribute("defaultColWidth").Should().BeNull();
        }
        new XlsxFileAdapter().Load(new MemoryStream(stream.ToArray())).Sheets[0].DefaultColumnWidth
            .Should().BeApproximately(LegacyXlsFileAdapter.FromBiffDefaultColumnWidth(10), 0.005);
    }
}
