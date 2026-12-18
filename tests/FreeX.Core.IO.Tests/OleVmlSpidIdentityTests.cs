using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class OleVmlSpidIdentityTests
{
    private static readonly XNamespace SheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace VmlNs = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace ExcelNs = "urn:schemas-microsoft-com:office:excel";
    private static readonly XNamespace OfficeNs = "urn:schemas-microsoft-com:office:office";

    private static (MemoryStream Stream, ZipArchive Archive, XElement Root, XDocument Rels) Create(bool ambiguous)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("xl/drawings/vmlDrawing1.vml").Open());
            writer.Write(new XElement("xml",
                new XAttribute(XNamespace.Xmlns + "v", VmlNs),
                new XAttribute(XNamespace.Xmlns + "o", OfficeNs),
                new XAttribute(XNamespace.Xmlns + "x", ExcelNs),
                new XElement(VmlNs + "shape", new XAttribute("id", "customShape"),
                    new XAttribute(OfficeNs + "spid", "_x0000_s1025"),
                    new XAttribute("style", "position:absolute;margin-left:10pt;margin-top:20pt;width:40pt;height:30pt"),
                    new XElement(ExcelNs + "ClientData", new XElement(ExcelNs + "Anchor", "1, 0, 2, 0, 3, 0, 4, 0"))),
                new XElement(VmlNs + "shape", new XAttribute("id", ambiguous ? "_x0000_s1025" : "other"),
                    new XAttribute(OfficeNs + "spid", "_x0000_s1026"),
                    new XAttribute("style", "visibility:visible"))).ToString());
        }
        stream.Position = 0;
        var archive = new ZipArchive(stream, ZipArchiveMode.Update, true);
        XNamespace drawing = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XElement Marker(string name, uint col, uint row) => new(SheetNs + name,
            new XElement(drawing + "col", col), new XElement(drawing + "colOff", 0),
            new XElement(drawing + "row", row), new XElement(drawing + "rowOff", 0));
        var root = new XElement(SheetNs + "worksheet",
            new XElement(SheetNs + "legacyDrawing", new XAttribute(RelNs + "id", "rId1")),
            new XElement(SheetNs + "oleObjects", new XElement(SheetNs + "oleObject", new XAttribute("shapeId", 1025),
                new XElement(SheetNs + "objectPr", new XElement(SheetNs + "anchor", Marker("from", 1, 2), Marker("to", 3, 4))))));
        var rels = new XDocument(new XElement(PackageNs + "Relationships",
            new XElement(PackageNs + "Relationship", new XAttribute("Id", "rId1"),
                new XAttribute("Type", RelNs.NamespaceName + "/vmlDrawing"), new XAttribute("Target", "../drawings/vmlDrawing1.vml"))));
        return (stream, archive, root, rels);
    }

    [Fact]
    public void SpidMatchesCustomVmlIdForVisibilityAndGeometry()
    {
        var fixture = Create(false);
        using var stream = fixture.Stream;
        using var archive = fixture.Archive;
        var item = new OleObjectModel
        {
            ShapeId = 1025, IsVisible = false,
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(1, 9525, 2, 19050),
                new DrawingAnchorPoint(3, 28575, 4, 38100))
        };
        var target = XlsxOleObjectVisibility.Load(archive, fixture.Root, _ => "xl/drawings/vmlDrawing1.vml").Find(1025);
        target.CanSet.Should().BeTrue();
        XlsxOleObjectVisibility.Save(archive, "xl/worksheets/sheet1.xml", fixture.Root, fixture.Rels, item);
        XlsxWorksheetOleObjectAnchorWriter.Save(archive, "xl/worksheets/sheet1.xml", fixture.Root, fixture.Rels,
            item, new Workbook("Test").AddSheet("Data"));
        var shapes = XlsxPackageXmlEditor.LoadXml(archive.GetEntry("xl/drawings/vmlDrawing1.vml")!).Descendants(VmlNs + "shape").ToArray();
        ((string?)shapes[0].Attribute("style")).Should().Contain("visibility:hidden").And.Contain("margin-left:10.75pt");
        shapes[0].Descendants(ExcelNs + "Anchor").Single().Value.Should().Be("1, 1, 2, 2, 3, 3, 4, 4");
        ((string?)shapes[1].Attribute("style")).Should().Be("visibility:visible");
    }

    [Fact]
    public void ConflictingIdAndSpidCannotBeEdited()
    {
        var fixture = Create(true);
        using var stream = fixture.Stream;
        using var archive = fixture.Archive;
        XlsxOleObjectVisibility.Load(archive, fixture.Root, _ => "xl/drawings/vmlDrawing1.vml")
            .Find(1025).CanSet.Should().BeFalse();
        Action change = () => XlsxOleObjectVisibility.Save(archive, "xl/worksheets/sheet1.xml",
            fixture.Root, fixture.Rels, new OleObjectModel { ShapeId = 1025, IsVisible = false });
        change.Should().Throw<InvalidDataException>();
    }
}
