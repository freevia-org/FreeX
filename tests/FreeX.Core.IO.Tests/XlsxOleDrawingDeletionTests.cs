using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxOleDrawingDeletionTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace D = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace A14 = "http://schemas.microsoft.com/office/drawing/2010/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace V = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace O = "urn:schemas-microsoft-com:office:office";

    [Fact]
    public void DeleteSaveUndoSave_CustomVmlIdWithMatchingSpidPreservesOtherSheet()
    {
        using var source = XlsxOleObjectVisibilityTests.CreateWorkbook(withDrawing: false);
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var vml = Read(zip, "xl/drawings/vmlDrawing1.vml");
            var shape = vml.Descendants(V + "shape").First();
            shape.SetAttributeValue("id", "customShape");
            shape.SetAttributeValue(O + "spid", "_x0000_s1025");
            XlsxPackageXmlEditor.ReplaceXml(zip, "xl/drawings/vmlDrawing1.vml", vml);
        }

        source.Position = 0;
        var adapter = new XlsxFileAdapter();
        var workbook = adapter.Load(source);
        var sheet = workbook.GetSheetAt(0);
        var item = sheet.OleObjects.Should().ContainSingle().Subject;
        var context = new TestCommandContext(workbook);
        var command = new DeleteDrawingObjectCommand(sheet.Id, SelectionPaneObjectKind.OleObject, item.Id);
        command.Apply(context).Success.Should().BeTrue();
        using var deleted = new MemoryStream();
        adapter.Save(workbook, deleted);
        deleted.Position = 0;
        using (var zip = new ZipArchive(deleted, ZipArchiveMode.Read, leaveOpen: true))
        {
            var first = VmlForSheet(zip, 1);
            var second = VmlForSheet(zip, 2);
            first.Should().NotBe(second);
            Read(zip, first).Descendants(V + "shape").Should().NotContain(s => (string?)s.Attribute(O + "spid") == "_x0000_s1025");
            Read(zip, second).Descendants(V + "shape").Should().ContainSingle(s => (string?)s.Attribute(O + "spid") == "_x0000_s1025");
        }

        command.Revert(context);
        using var restored = new MemoryStream();
        adapter.Save(workbook, restored);
        restored.Position = 0;
        using (var zip = new ZipArchive(restored, ZipArchiveMode.Read, leaveOpen: true))
        {
            var shape = Read(zip, VmlForSheet(zip, 1)).Descendants(V + "shape")
                .Single(s => (string?)s.Attribute(O + "spid") == "_x0000_s1025");
            ((string?)shape.Attribute("id")).Should().Be("customShape");
        }
        restored.Position = 0;
        adapter.Load(restored).GetSheetAt(0).OleObjects.Should().ContainSingle();
    }

    private static string VmlForSheet(ZipArchive zip, int index)
    {
        var path = $"xl/worksheets/sheet{index}.xml";
        var sheet = Read(zip, path);
        var id = (string)sheet.Root!.Element(S + "legacyDrawing")!.Attribute(R + "id")!;
        var rels = Read(zip, XlsxPackagePath.GetRelationshipPartPath(path));
        var target = (string)rels.Root!.Elements(P + "Relationship").Single(r => (string?)r.Attribute("Id") == id).Attribute("Target")!;
        return XlsxPackagePath.ResolveRelationshipTarget(path, target);
    }

    [Fact]
    public void DeleteSaveUndoSave_RestoresHiddenWrapperWithoutChangingSharedDrawing()
    {
        using var source = XlsxOleObjectVisibilityTests.CreateWorkbook();
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var drawing = Read(zip, "xl/drawings/drawing1.xml");
            var anchor = drawing.Root!.Element(D + "twoCellAnchor")!;
            anchor.Descendants(D + "cNvPr").Single().SetAttributeValue("hidden", "1");
            var unrelated = new XElement(anchor);
            unrelated.Descendants(D + "cNvPr").Single().SetAttributeValue("id", "9001");
            unrelated.Descendants(D + "cNvPr").Single().SetAttributeValue("name", "Unrelated");
            unrelated.Descendants(A14 + "compatExt").Remove();
            drawing.Root.Add(unrelated);
            anchor.Descendants(D + "spPr").Single().Add(new XElement(A + "blipFill",
                new XElement(A + "blip", new XAttribute(R + "embed", "rIdImage")),
                new XElement(A + "stretch", new XElement(A + "fillRect"))));
            XlsxPackageXmlEditor.EnsureDefaultContentType(zip, "png", "image/png");
            using (var image = zip.CreateEntry("xl/media/oleFixture.png").Open())
                image.Write(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/p9sAAAAASUVORK5CYII="));
            var drawingRelsPath = XlsxPackagePath.GetRelationshipPartPath("xl/drawings/drawing1.xml");
            var drawingRels = Read(zip, drawingRelsPath);
            drawingRels.Root!.Add(new XElement(P + "Relationship", new XAttribute("Id", "rIdImage"),
                new XAttribute("Type", R.NamespaceName + "/image"), new XAttribute("Target", "../media/oleFixture.png")));
            XlsxPackageXmlEditor.ReplaceXml(zip, drawingRelsPath, drawingRels);
            XlsxPackageXmlEditor.ReplaceXml(zip, "xl/drawings/drawing1.xml", drawing);
            var vml = Read(zip, "xl/drawings/vmlDrawing1.vml");
            vml.Descendants(XName.Get("shape", "urn:schemas-microsoft-com:vml")).First()
                .SetAttributeValue("style", "position:absolute;visibility:hidden");
            XlsxPackageXmlEditor.ReplaceXml(zip, "xl/drawings/vmlDrawing1.vml", vml);
        }

        source.Position = 0;
        var adapter = new XlsxFileAdapter();
        var workbook = adapter.Load(source);
        var sheet = workbook.GetSheetAt(0);
        var item = sheet.OleObjects.Should().ContainSingle().Subject;
        item.IsVisible.Should().BeFalse();
        var context = new TestCommandContext(workbook);
        var command = new DeleteDrawingObjectCommand(sheet.Id, SelectionPaneObjectKind.OleObject, item.Id);
        command.Apply(context).Success.Should().BeTrue();
        using var deleted = new MemoryStream();
        adapter.Save(workbook, deleted);
        using (var zip = new ZipArchive(deleted, ZipArchiveMode.Read, leaveOpen: true))
        {
            var first = DrawingForSheet(zip, 1);
            var second = DrawingForSheet(zip, 2);
            first.Should().NotBe(second);
            Read(zip, first).Descendants(A14 + "compatExt").Should().BeEmpty();
            Read(zip, first).Descendants(D + "cNvPr").Should().ContainSingle(p => (string?)p.Attribute("name") == "Unrelated");
            Read(zip, second).Descendants(A14 + "compatExt").Should().ContainSingle();
        }

        command.Revert(context);
        using var restored = new MemoryStream();
        adapter.Save(workbook, restored);
        using (var zip = new ZipArchive(restored, ZipArchiveMode.Read, leaveOpen: true))
        {
            var first = Read(zip, DrawingForSheet(zip, 1));
            var second = Read(zip, DrawingForSheet(zip, 2));
            first.Descendants(A14 + "compatExt").Should().ContainSingle();
            first.Descendants(D + "cNvPr").Should().ContainSingle(p => (string?)p.Attribute("name") == "Unrelated");
            ((string?)first.Descendants(D + "cNvPr").Single(p => (string?)p.Attribute("id") == "1025").Attribute("hidden"))
                .Should().Be("1");
            second.Descendants(A14 + "compatExt").Should().ContainSingle();
            var drawingPath = DrawingForSheet(zip, 1);
            var imageId = (string)first.Descendants(A + "blip").Single().Attribute(R + "embed")!;
            var imageRel = Read(zip, XlsxPackagePath.GetRelationshipPartPath(drawingPath)).Root!
                .Elements(P + "Relationship").Single(r => (string?)r.Attribute("Id") == imageId);
            var imagePath = XlsxPackagePath.ResolveRelationshipTarget(drawingPath, (string)imageRel.Attribute("Target")!);
            imagePath.Should().Be("xl/media/oleFixture.png");
            zip.GetEntry(imagePath).Should().NotBeNull();
        }
        restored.Position = 0;
        var reloaded = adapter.Load(restored);
        reloaded.GetSheetAt(0).OleObjects.Should().ContainSingle().Subject.IsVisible.Should().BeFalse();
        reloaded.GetSheetAt(1).OleObjects.Should().ContainSingle().Subject.IsVisible.Should().BeFalse();
    }

    [Fact]
    public void Capture_DuplicateCompatibilityIds_RefusesAmbiguousDrawing()
    {
        using var source = XlsxOleObjectVisibilityTests.CreateWorkbook();
        using var zip = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true);
        var drawing = Read(zip, "xl/drawings/drawing1.xml");
        drawing.Root!.Add(new XElement(drawing.Root.Element(D + "twoCellAnchor")!));
        XlsxPackageXmlEditor.ReplaceXml(zip, "xl/drawings/drawing1.xml", drawing);
        const string sheetPath = "xl/worksheets/sheet1.xml";
        var sheet = Read(zip, sheetPath);
        var rels = Read(zip, XlsxPackagePath.GetRelationshipPartPath(sheetPath));
        Action capture = () => XlsxOleDrawingAnchor.Capture(zip, sheetPath, sheet.Root!, rels, 1025);
        capture.Should().Throw<InvalidDataException>();
    }
    [Fact]
    public void Move_SynchronizesModernWrapperWithoutChangingSharedDrawing()
    {
        using var source = XlsxOleObjectVisibilityTests.CreateWorkbook();
        using var zip = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true);
        const string sheetPath = "xl/worksheets/sheet1.xml";
        var sheet = Read(zip, sheetPath).Root!;
        var rels = Read(zip, XlsxPackagePath.GetRelationshipPartPath(sheetPath));
        sheet.Element(S + "legacyDrawing")!.Remove();
        static XElement Marker(string name, uint col, long colOffset, uint row, long rowOffset) =>
            new(S + name, new XElement(D + "col", col), new XElement(D + "colOff", colOffset),
                new XElement(D + "row", row), new XElement(D + "rowOff", rowOffset));
        sheet.Descendants(S + "oleObject").Single().Add(new XElement(S + "objectPr",
            new XElement(S + "anchor", Marker("from", 0, 0, 0, 0), Marker("to", 2, 0, 3, 0))));
        var item = new OleObjectModel
        {
            ShapeId = 1025,
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(1, 9525, 2, 19050),
                new DrawingAnchorPoint(4, 28575, 5, 38100))
        };
        XlsxWorksheetOleObjectAnchorWriter.Save(zip, sheetPath, sheet, rels, item, new Workbook("Test").AddSheet("Data"));
        var drawingId = (string)sheet.Element(S + "drawing")!.Attribute(R + "id")!;
        var target = (string)rels.Root!.Elements(P + "Relationship").Single(r => (string?)r.Attribute("Id") == drawingId).Attribute("Target")!;
        var drawingPath = XlsxPackagePath.ResolveRelationshipTarget(sheetPath, target);
        drawingPath.Should().NotBe("xl/drawings/drawing1.xml");
        var moved = Read(zip, drawingPath).Root!.Element(D + "twoCellAnchor")!;
        moved.Element(D + "from")!.Element(D + "col")!.Value.Should().Be("1");
        moved.Element(D + "from")!.Element(D + "rowOff")!.Value.Should().Be("19050");
        moved.Element(D + "to")!.Element(D + "colOff")!.Value.Should().Be("28575");
        moved.Element(D + "to")!.Element(D + "row")!.Value.Should().Be("5");
        Read(zip, "xl/drawings/drawing1.xml").Root!.Element(D + "twoCellAnchor")!
            .Element(D + "from")!.Element(D + "col")!.Value.Should().Be("0");
    }
    private static string DrawingForSheet(ZipArchive zip, int index)
    {
        var path = $"xl/worksheets/sheet{index}.xml";
        var sheet = Read(zip, path);
        var id = (string)sheet.Root!.Element(S + "drawing")!.Attribute(R + "id")!;
        var rels = Read(zip, XlsxPackagePath.GetRelationshipPartPath(path));
        var target = (string)rels.Root!.Elements(P + "Relationship").Single(r => (string?)r.Attribute("Id") == id).Attribute("Target")!;
        return XlsxPackagePath.ResolveRelationshipTarget(path, target);
    }

    private static XDocument Read(ZipArchive zip, string path) => XlsxPackageXmlEditor.LoadXml(zip.GetEntry(path)!);
}
