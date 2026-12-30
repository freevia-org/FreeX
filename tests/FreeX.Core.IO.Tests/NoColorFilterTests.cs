using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.POIFS.FileSystem;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel's filters by "No Fill" and by "Automatic" font color name no color. In .xlsx their dxf has a
/// fill with pattern none, or an automatic foreground beside the window background; FreeX read those
/// as black and white. In .xls their AutoFilter12 dxf has no color; FreeX did not read or write them.
/// </summary>
public sealed class NoColorFilterTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    // The dxfs Excel writes for the two filters.
    private const string ExcelNoFillDxf =
        "<dxf xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fill><patternFill patternType=\"none\">" +
        "<fgColor indexed=\"64\"/><bgColor indexed=\"65\"/></patternFill></fill></dxf>";

    private const string ExcelAutomaticFontDxf =
        "<dxf xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fill><patternFill patternType=\"solid\">" +
        "<fgColor auto=\"1\"/><bgColor indexed=\"65\"/></patternFill></fill></dxf>";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExcelsXlsxFilter_IsReadWithNoColor(bool cellColor)
    {
        var file = WithDxf(SaveXlsx(Filtered(cellColor, new CellColor(255, 0, 0))), cellColor ? ExcelNoFillDxf : ExcelAutomaticFontDxf);

        var colorFilter = new XlsxFileAdapter().Load(new MemoryStream(file)).Sheets[0].AutoFilter!.FilterColumns.Single().ColorFilter!;

        colorFilter.CellColor.Should().Be(cellColor);
        colorFilter.Color.Should().BeNull();
    }

    [Theory]
    [InlineData(true, "FFFF38A006800000C020")]
    [InlineData(false, "FFFF38A006800004C020")]
    public void XlsFilter_IsWrittenAsExcelWritesIt_AndReadBack(bool cellColor, string excelDxf)
    {
        var saved = SaveXls(Filtered(cellColor, null));

        var autoFilter12 = Records(saved, 0x087E).Single();
        Convert.ToHexString(autoFilter12[60..]).Should().Be(excelDxf);
        BitConverter.ToUInt32(autoFilter12, 18).Should().Be(cellColor ? 1u : 2u);
        var colorFilter = new LegacyXlsFileAdapter().Load(new MemoryStream(saved)).Sheets[0].AutoFilter!.FilterColumns.Single().ColorFilter!;
        colorFilter.CellColor.Should().Be(cellColor);
        colorFilter.Color.Should().BeNull();
    }

    private static Workbook Filtered(bool cellColor, CellColor? color)
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("k"));
        for (uint row = 2; row <= 7; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue("v" + row));
        sheet.AutoFilter = new WorksheetAutoFilterModel("A1:A7", null);
        sheet.AutoFilter.FilterColumns.Add(new WorksheetAutoFilterColumnModel(0, [])
        {
            ColorFilter = new WorksheetAutoFilterColorFilterModel(CellColor: cellColor, Color: color),
        });
        sheet.FilterHiddenRows.UnionWith([3u, 5u, 7u]);
        return workbook;
    }

    private static byte[] WithDxf(byte[] file, string dxf)
    {
        using var stream = new MemoryStream();
        stream.Write(file);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry("xl/styles.xml")!;
            XDocument styles;
            using (var reader = entry.Open())
                styles = XDocument.Load(reader);
            styles.Root!.Element(Main + "dxfs")!.ReplaceNodes(XElement.Parse(dxf));
            entry.Delete();
            using var writer = archive.CreateEntry("xl/styles.xml").Open();
            styles.Save(writer);
        }

        return stream.ToArray();
    }

    private static byte[] SaveXlsx(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static byte[] SaveXls(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static List<byte[]> Records(byte[] file, int sid)
    {
        using var stream = new POIFSFileSystem(new MemoryStream(file)).CreateDocumentInputStream("Workbook");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var data = copy.ToArray();
        var records = new List<byte[]>();
        for (var offset = 0; offset + 4 <= data.Length;)
        {
            var recordSid = data[offset] | data[offset + 1] << 8;
            var length = data[offset + 2] | data[offset + 3] << 8;
            if (recordSid == sid)
                records.Add(data[(offset + 4)..(offset + 4 + length)]);
            offset += 4 + length;
        }

        return records;
    }
}
