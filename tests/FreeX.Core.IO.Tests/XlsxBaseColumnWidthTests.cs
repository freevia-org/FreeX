using System.IO.Compression;
using System.Text.RegularExpressions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxBaseColumnWidthTests
{
    [Theory]
    [InlineData("<sheetFormatPr baseColWidth=\"10\" defaultRowHeight=\"15\"/>", 10.71)]
    [InlineData("<sheetFormatPr baseColWidth=\"8\" defaultRowHeight=\"15\"/>", 8.43)]
    [InlineData("<sheetFormatPr baseColWidth=\"10\" defaultColWidth=\"20\" defaultRowHeight=\"15\"/>", 19.29)] // 140px
    public void Load_SheetWithBaseColumnWidthOnly_SizesUnsetColumnsLikeExcel(string sheetFormat, double expectedWidth)
    {
        // Excel sizes unset columns from baseColWidth when defaultColWidth is absent (POI 47804.xlsx:
        // baseColWidth 10 -> 80 px columns, which CELL("width") reports as 10).
        var source = new Workbook("t");
        var sheet = source.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(source, saved);

        using var patched = new MemoryStream();
        saved.Position = 0;
        saved.CopyTo(patched);
        using (var zip = new ZipArchive(patched, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("xl/worksheets/sheet1.xml")!;
            string xml;
            using (var reader = new StreamReader(entry.Open()))
                xml = reader.ReadToEnd();
            xml = Regex.Replace(xml, "<(x:)?sheetFormatPr[^>]*/>", "");
            var prefix = xml.Contains("<x:sheetData", StringComparison.Ordinal) ? "x:" : "";
            xml = xml.Replace("<" + prefix + "sheetData", sheetFormat.Replace("<sheetFormatPr", "<" + prefix + "sheetFormatPr", StringComparison.Ordinal) + "<" + prefix + "sheetData", StringComparison.Ordinal);
            entry.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open());
            writer.Write(xml);
        }

        patched.Position = 0;
        var loaded = new XlsxFileAdapter().Load(patched);

        loaded.Sheets[0].DefaultColumnWidth.Should().BeApproximately(expectedWidth, 0.01);
    }
}
