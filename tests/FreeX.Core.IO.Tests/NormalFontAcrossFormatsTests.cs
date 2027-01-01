using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The Normal style's font and the default row height it gives survive a change of format. An .xls
/// workbook in Arial 10 (or Aptos Narrow 11) became Calibri 11 in .xlsx, so Excel gave values typed
/// into empty cells Calibri, and its default row height was written as a custom 12.75pt where Excel
/// shows 12.5pt. An .xlsx default of 14.5pt became 14.25pt in .xls. Checked in Excel.
/// </summary>
public sealed class NormalFontAcrossFormatsTests
{
    private static byte[] ArialXls()
    {
        var workbook = new Workbook("Arial", new CellStyle { FontName = "Arial", FontSize = 10 });
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        using var saved = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, saved);

        // As Excel writes it: DEFAULTROWHEIGHT is Arial 10's natural 12.5pt, without fUnsynced.
        var bytes = saved.ToArray();
        byte[] header = [0x25, 0x02, 0x04, 0x00];
        var at = bytes.AsSpan().IndexOf(header);
        at.Should().BeGreaterThan(0);
        bytes.AsSpan(at + 4).IndexOf(header).Should().Be(-1);
        bytes[at + 4] = 0;
        bytes[at + 5] = 0;
        bytes[at + 6] = 250;
        bytes[at + 7] = 0;
        return bytes;
    }

    private static XDocument Part(byte[] package, string name)
    {
        using var archive = new ZipArchive(new MemoryStream(package));
        using var entry = archive.GetEntry(name)!.Open();
        return XDocument.Load(entry);
    }

    private static byte[] Save(IFileAdapter adapter, Workbook workbook)
    {
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        return stream.ToArray();
    }

    [Fact]
    public void AnXlsWorkbook_KeepsItsNormalFont()
    {
        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(ArialXls()));

        var normal = workbook.GetStyle(StyleId.Default);
        (normal.FontName, normal.FontSize).Should().Be(("Arial", 10));
    }

    [Fact]
    public void XlsToXlsx_WritesTheNormalFontAndTheNaturalDefaultRowHeight()
    {
        var xlsx = Save(new XlsxFileAdapter(), new LegacyXlsFileAdapter().Load(new MemoryStream(ArialXls())));

        var styles = Part(xlsx, "xl/styles.xml");
        XNamespace ns = styles.Root!.Name.Namespace;
        var normalFontId = (int)styles.Root.Element(ns + "cellStyleXfs")!.Elements(ns + "xf").First().Attribute("fontId")!;
        var normalFont = styles.Root.Element(ns + "fonts")!.Elements(ns + "font").ElementAt(normalFontId);
        ((string?)normalFont.Element(ns + "name")?.Attribute("val")).Should().Be("Arial");
        ((string?)normalFont.Element(ns + "sz")?.Attribute("val")).Should().Be("10");

        var format = Part(xlsx, "xl/worksheets/sheet1.xml").Descendants().Single(e => e.Name.LocalName == "sheetFormatPr");
        ((string?)format.Attribute("defaultRowHeight")).Should().Be("12.5");
        format.Attribute("customHeight").Should().BeNull();
    }

    [Fact]
    public void XlsxToXls_WritesTheNaturalDefaultRowHeightAsExcelWroteIt()
    {
        var xlsx = Save(new XlsxFileAdapter(), new LegacyXlsFileAdapter().Load(new MemoryStream(ArialXls())));

        var xls = Save(new LegacyXlsFileAdapter(), new XlsxFileAdapter().Load(new MemoryStream(xlsx)));

        var hssf = new HSSFWorkbook(new MemoryStream(xls));
        hssf.GetSheetAt(0).DefaultRowHeight.Should().Be(250);
        hssf.GetFontAt(hssf.GetCellStyleAt(0).FontIndex).FontName.Should().Be("Arial");
    }
}
