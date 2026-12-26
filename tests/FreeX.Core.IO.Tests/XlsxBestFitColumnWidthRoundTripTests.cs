using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ClosedXML.Excel;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxBestFitColumnWidthRoundTripTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BestFitWidthWithoutCustomWidthSurvivesFullSave(bool editWidth)
    {
        using var source = new MemoryStream();
        using (var excel = new XLWorkbook())
        {
            var sheet = excel.AddWorksheet("Data");
            sheet.Cell("B1").Value = "A long heading";
            sheet.Column(2).Width = 25;
            excel.SaveAs(source);
        }

        source.Position = 0;
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("xl/worksheets/sheet1.xml")!;
            XDocument xml;
            using (var input = entry.Open()) xml = XDocument.Load(input);
            var col = xml.Descendants(Ns + "col").Single(c => (string?)c.Attribute("min") == "2");
            col.SetAttributeValue("width", "24.5");
            col.SetAttributeValue("customWidth", null);
            col.SetAttributeValue("bestFit", "1");
            entry.Delete();
            using var output = zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
            xml.Save(output);
        }

        source.Position = 0;
        var adapter = new XlsxFileAdapter();
        var workbook = adapter.Load(source);
        var expected = ExcelColumnWidthConverter.FileWidthToColumnWidth(24.5);
        workbook.GetSheetAt(0).ColumnWidths[2].Should().BeApproximately(expected, 0.000001);
        if (editWidth)
            workbook.GetSheetAt(0).ColumnWidths[2] = ExcelColumnWidthConverter.FileWidthToColumnWidth(30);
        workbook.AddSheet("Other");
        using var saved = new MemoryStream();
        adapter.Save(workbook, saved);
        saved.Position = 0;
        using var result = new ZipArchive(saved, ZipArchiveMode.Read);
        using var sheetXml = result.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var columns = XDocument.Load(sheetXml).Descendants(Ns + "col").ToArray();
        var restored = columns.Single(c => uint.Parse(c.Attribute("min")!.Value, CultureInfo.InvariantCulture) <= 2 &&
                                           uint.Parse(c.Attribute("max")!.Value, CultureInfo.InvariantCulture) >= 2);
        double.Parse(restored.Attribute("width")!.Value, CultureInfo.InvariantCulture)
            .Should().BeApproximately(editWidth ? 30 : 24.5, 0.000001);
        if (editWidth)
        {
            restored.Attribute("bestFit").Should().BeNull();
            restored.Attribute("customWidth")!.Value.Should().Be("1");
        }
        else
        {
            restored.Attribute("bestFit")!.Value.Should().Be("1");
            restored.Attribute("customWidth").Should().BeNull();
        }
    }
}
