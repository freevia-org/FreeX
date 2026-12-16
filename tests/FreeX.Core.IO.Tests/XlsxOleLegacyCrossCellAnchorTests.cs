using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxOleLegacyCrossCellAnchorTests
{
    [Fact]
    public void CrossCellMoveAndResize_UsesVisibleWorksheetMetricsAndReverses()
    {
        XNamespace sheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace packageNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace vmlNs = "urn:schemas-microsoft-com:vml";
        XNamespace excelNs = "urn:schemas-microsoft-com:office:excel";
        var root = new XElement(sheetNs + "worksheet",
            new XElement(sheetNs + "legacyDrawing", new XAttribute(relNs + "id", "rId1")),
            new XElement(sheetNs + "oleObjects", new XElement(sheetNs + "oleObject", new XAttribute("shapeId", 1025))));
        var rels = new XDocument(new XElement(packageNs + "Relationships",
            new XElement(packageNs + "Relationship", new XAttribute("Id", "rId1"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/vmlDrawing"),
                new XAttribute("Target", "../drawings/vmlDrawing1.vml"))));
        using var stream = new MemoryStream();
        using (var created = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(created.CreateEntry("xl/drawings/vmlDrawing1.vml").Open()))
            writer.Write("<xml xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:x=\"urn:schemas-microsoft-com:office:excel\"><v:shape id=\"_x0000_s1025\" style=\"position:absolute;margin-left:10pt;margin-top:20pt;width:160pt;height:100pt\"><x:ClientData><x:Anchor>0, 0, 0, 0, 3, 0, 3, 0</x:Anchor></x:ClientData></v:shape></xml>");

        var sheet = new Workbook("Metrics").AddSheet("Data");
        sheet.DefaultColumnWidth = 10;
        sheet.DefaultRowHeight = 20;
        sheet.ColumnWidths[2] = 5;
        sheet.RowHeights[2] = 30;
        sheet.HiddenCols.Add(3);
        sheet.FilterHiddenRows.Add(3);
        var original = new DrawingAnchorRange(new DrawingAnchorPoint(0, 0, 0, 0), new DrawingAnchorPoint(3, 0, 3, 0));
        var item = new OleObjectModel
        {
            ShapeId = 1025,
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(3, 9525, 3, 9525), new DrawingAnchorPoint(4, 19050, 4, 19050)),
        };
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Update);
        XlsxWorksheetOleObjectAnchorWriter.Save(archive, "xl/worksheets/sheet1.xml", root, rels, item, sheet);
        var moved = XlsxPackageXmlEditor.LoadXml(archive.GetEntry("xl/drawings/vmlDrawing1.vml")!);
        var shape = moved.Descendants(vmlNs + "shape").Single();
        shape.Element(excelNs + "ClientData")!.Element(excelNs + "Anchor")!.Value.Should().Be("3, 1, 3, 1, 4, 2, 4, 2");
        ((string?)shape.Attribute("style")).Should().Contain("margin-left:100.75pt")
            .And.Contain("margin-top:58.25pt").And.Contain("width:130.75pt").And.Contain("height:78.25pt");

        item.Anchor = original;
        XlsxWorksheetOleObjectAnchorWriter.Save(archive, "xl/worksheets/sheet1.xml", root, rels, item, sheet);
        var undone = XlsxPackageXmlEditor.LoadXml(archive.GetEntry("xl/drawings/vmlDrawing1.vml")!);
        var restored = undone.Descendants(vmlNs + "shape").Single();
        restored.Element(excelNs + "ClientData")!.Element(excelNs + "Anchor")!.Value.Should().Be("0, 0, 0, 0, 3, 0, 3, 0");
        ((string?)restored.Attribute("style")).Should().Contain("margin-left:10pt")
            .And.Contain("margin-top:20pt").And.Contain("width:160pt").And.Contain("height:100pt");
    }
}
