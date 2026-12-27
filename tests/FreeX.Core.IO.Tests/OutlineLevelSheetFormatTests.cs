using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel records the deepest row and column outline levels on sheetFormatPr; it sizes the outline
/// gutter from them.
/// </summary>
public sealed class OutlineLevelSheetFormatTests
{
    [Fact]
    public void GroupedRowsAndColumns_WriteOutlineLevelRowAndCol()
    {
        var workbook = new Workbook("Outline");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 1; row <= 5; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
        sheet.RowOutlineLevels[2] = 1;
        sheet.ColOutlineLevels[3] = 2;

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);

        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        using var reader = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var ns = XNamespace.Get("http://schemas.openxmlformats.org/spreadsheetml/2006/main");
        var format = XDocument.Load(reader).Descendants(ns + "sheetFormatPr").Single();
        ((string?)format.Attribute("outlineLevelRow")).Should().Be("1");
        ((string?)format.Attribute("outlineLevelCol")).Should().Be("2");
    }
}
