using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxOleObjectPrintTests
{
    private static readonly XNamespace SheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace VmlNs = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace ExcelNs = "urn:schemas-microsoft-com:office:excel";
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private const string SheetPath = "xl/worksheets/sheet1.xml";
    private const string RelsPath = "xl/worksheets/_rels/sheet1.xml.rels";
    private const string VmlPath = "xl/drawings/vmlDrawing1.vml";

    [Fact]
    public void SaveAndReload_PrintFlagUpdatesModernAndLegacyWithoutChangingSharedVml()
    {
        using var source = XlsxOleObjectVisibilityTests.CreateWorkbook(withDrawing: false);
        using (var archive = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var worksheet = Read(archive, SheetPath);
            worksheet.Descendants(SheetNs + "oleObject").Single()
                .Add(new XElement(SheetNs + "objectPr", new XAttribute("print", "0"),
                    new XElement(SheetNs + "anchor", Marker("from", 0, 0), Marker("to", 2, 3))));
            XlsxPackageXmlEditor.ReplaceXml(archive, SheetPath, worksheet);
            var vml = Read(archive, VmlPath);
            vml.Descendants(VmlNs + "shape").Single(shape => (string?)shape.Attribute("id") == "_x0000_s1025")
                .Add(new XElement(ExcelNs + "ClientData", new XAttribute("ObjectType", "Pict"),
                    new XElement(ExcelNs + "PrintObject", "False")));
            XlsxPackageXmlEditor.ReplaceXml(archive, VmlPath, vml);
        }

        var adapter = new XlsxFileAdapter();
        source.Position = 0;
        var workbook = adapter.Load(source);
        var item = workbook.GetSheetAt(0).OleObjects.Should().ContainSingle().Subject;
        item.PrintObject.Should().BeFalse();
        workbook.GetSheetAt(1).OleObjects.Should().ContainSingle().Subject.PrintObject.Should().BeFalse();
        item.PrintObject = true;
        using var saved = new MemoryStream();
        adapter.Save(workbook, saved);
        saved.Position = 0;
        var reloaded = adapter.Load(saved);
        reloaded.GetSheetAt(0).OleObjects.Should().ContainSingle().Subject.PrintObject.Should().BeTrue();
        reloaded.GetSheetAt(1).OleObjects.Should().ContainSingle().Subject.PrintObject.Should().BeFalse();

        saved.Position = 0;
        using var result = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true);
        var modern = Read(result, SheetPath).Descendants(SheetNs + "objectPr").Single();
        modern.Attribute("print").Should().BeNull();
        var rels = Read(result, RelsPath);
        var legacyId = (string)Read(result, SheetPath).Root!.Element(SheetNs + "legacyDrawing")!.Attribute(RelNs + "id")!;
        var target = (string)rels.Root!.Elements(PackageNs + "Relationship")
            .Single(rel => (string?)rel.Attribute("Id") == legacyId).Attribute("Target")!;
        var privateVml = XlsxPackagePath.ResolveRelationshipTarget(SheetPath, target);
        privateVml.Should().NotBe(VmlPath);
        Read(result, privateVml).Descendants(ExcelNs + "PrintObject").Single().Value.Should().Be("True");
        Read(result, VmlPath).Descendants(ExcelNs + "PrintObject").Single().Value.Should().Be("False");

        reloaded.GetSheetAt(0).OleObjects[0].PrintObject = false;
        using var again = new MemoryStream();
        adapter.Save(reloaded, again);
        again.Position = 0;
        adapter.Load(again).GetSheetAt(0).OleObjects.Should().ContainSingle().Subject.PrintObject.Should().BeFalse();
    }

    [Fact]
    public void Save_UnknownLegacyPrintFlagRefusesToRewrite()
    {
        using var source = XlsxOleObjectVisibilityTests.CreateWorkbook(withDrawing: false);
        using var archive = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true);
        var vml = Read(archive, VmlPath);
        vml.Descendants(VmlNs + "shape").Single(shape => (string?)shape.Attribute("id") == "_x0000_s1025")
            .Add(new XElement(ExcelNs + "ClientData", new XAttribute("ObjectType", "Pict"),
                new XElement(ExcelNs + "PrintObject", "unknown")));
        XlsxPackageXmlEditor.ReplaceXml(archive, VmlPath, vml);
        var root = Read(archive, SheetPath).Root!;
        var rels = Read(archive, RelsPath);
        var before = Read(archive, VmlPath).ToString();
        Action save = () => XlsxOleObjectPrint.Save(archive, SheetPath, root, rels,
            new FreeX.Core.Model.OleObjectModel { ShapeId = 1025, PrintObject = false });
        save.Should().Throw<InvalidDataException>();
        Read(archive, VmlPath).ToString().Should().Be(before);
    }

    private static XDocument Read(ZipArchive archive, string path) =>
        XlsxPackageXmlEditor.LoadXml(archive.GetEntry(path)!);

    private static XElement Marker(string name, int column, int row) =>
        new(SheetNs + name, new XElement(DrawingNs + "col", column), new XElement(DrawingNs + "colOff", 0),
            new XElement(DrawingNs + "row", row), new XElement(DrawingNs + "rowOff", 0));
}
