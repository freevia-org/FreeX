using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ClosedXML.Excel;
using FluentAssertions;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxFractionalRowHeightRoundTripTests
{
    [Theory]
    [InlineData(15.3)]
    [InlineData(22.7)]
    public void AuthoredFractionalRowHeightSurvivesFullSave(double points)
    {
        using var source = new MemoryStream();
        using (var excel = new XLWorkbook())
        {
            var sheet = excel.AddWorksheet("Data");
            sheet.Cell("A1").Value = "Sample";
            sheet.Row(1).Height = points;
            excel.SaveAs(source);
        }

        source.Position = 0;
        var adapter = new XlsxFileAdapter();
        var workbook = adapter.Load(source);
        workbook.GetSheetAt(0).RowHeights[1].Should().BeApproximately(points * 96 / 72, 0.000001);
        // A structural edit forces a full save rather than copying the original worksheet XML.
        workbook.AddSheet("Other");
        using var saved = new MemoryStream();
        adapter.Save(workbook, saved);
        adapter.LastSaveDiagnostics.Path.Should().Be(XlsxSavePath.FullSave);

        saved.Position = 0;
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true);
        using var xmlStream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var xml = XDocument.Load(xmlStream);
        var ns = xml.Root!.Name.Namespace;
        var row = xml.Descendants(ns + "row").Single(r => (string?)r.Attribute("r") == "1");
        var savedPoints = double.Parse(row.Attribute("ht")!.Value, CultureInfo.InvariantCulture);
        savedPoints.Should().BeApproximately(points, 0.000001);
    }
}
