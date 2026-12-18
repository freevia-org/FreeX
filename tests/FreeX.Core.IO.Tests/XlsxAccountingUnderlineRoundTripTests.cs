using System.IO.Compression;
using System.Xml.Linq;
using ClosedXML.Excel;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxAccountingUnderlineRoundTripTests
{
    [Theory]
    [InlineData(XLFontUnderlineValues.Single, "single")]
    [InlineData(XLFontUnderlineValues.Double, "double")]
    [InlineData(XLFontUnderlineValues.SingleAccounting, "singleAccounting")]
    [InlineData(XLFontUnderlineValues.DoubleAccounting, "doubleAccounting")]
    public void FullRebuild_PreservesCellFontUnderlineVariant(XLFontUnderlineValues underline, string expected)
    {
        using var source = new MemoryStream();
        using (var excel = new XLWorkbook())
        {
            var sheet = excel.AddWorksheet("Sheet1");
            sheet.Cell("A1").Value = "Sample";
            sheet.Cell("A1").Style.Font.Underline = underline;
            excel.SaveAs(source);
        }

        source.Position = 0;
        var adapter = new XlsxFileAdapter();
        var workbook = adapter.Load(source);
        var target = workbook.GetSheetAt(0);
        var cell = target.GetCell(1, 1)!;
        var style = workbook.GetStyle(cell.StyleId).Clone();
        style.Bold = true;
        cell.StyleId = workbook.RegisterStyle(style);
        var temporary = workbook.AddSheet("__Temporary__");
        workbook.RemoveSheet(temporary.Id);
        target.SetCell(new CellAddress(target.Id, 2, 1), new TextValue("Unrelated"));

        using var output = new MemoryStream();
        adapter.Save(workbook, output);
        adapter.LastSaveDiagnostics!.Path.Should().Be(XlsxSavePath.FullSave);
        output.Position = 0;
        using var package = new ZipArchive(output, ZipArchiveMode.Read);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var sheetStream = package.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var savedCell = XDocument.Load(sheetStream).Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "A1");
        var styleIndex = (int?)savedCell.Attribute("s") ?? 0;
        using var stylesStream = package.GetEntry("xl/styles.xml")!.Open();
        var styles = XDocument.Load(stylesStream).Root!;
        var xf = styles.Element(ns + "cellXfs")!.Elements(ns + "xf").ElementAt(styleIndex);
        var font = styles.Element(ns + "fonts")!.Elements(ns + "font").ElementAt((int?)xf.Attribute("fontId") ?? 0);
        var underlineElement = font.Element(ns + "u");
        underlineElement.Should().NotBeNull();
        var actual = (string?)underlineElement!.Attribute("val") ?? "single";
        actual.Should().Be(expected);
    }
}
