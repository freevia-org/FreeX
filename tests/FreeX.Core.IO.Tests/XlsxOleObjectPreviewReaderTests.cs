using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxOleObjectPreviewReaderTests
{
    private static readonly XNamespace WorksheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace ContentTypeNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace McNs = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly XNamespace XdrNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly byte[] PreviewBytes = [0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3, 4];

    [Fact]
    public void Load_ModernOleObject_ReadsPreviewPictureAnchorAndProgId()
    {
        var loaded = LoadWithOle(modern: true);

        var ole = loaded.GetSheetAt(0).OleObjects.Should().ContainSingle().Subject;
        ole.ProgId.Should().Be("Word.Document.12");
        ole.ShapeId.Should().Be(1025u);
        ole.DisplayAsIcon.Should().BeFalse();
        ole.PreviewImageBytes.Should().Equal(PreviewBytes);
        ole.PreviewContentType.Should().Be("image/png");
        ole.Anchor.Should().Be(new DrawingAnchorRange(
            new DrawingAnchorPoint(1, 9525 * 3, 2, 9525 * 4),
            new DrawingAnchorPoint(5, 0, 12, 9525 * 2)));
    }

    [Fact]
    public void Load_LegacyOleObject_FallsBackToVmlImageAndAnchor()
    {
        var loaded = LoadWithOle(modern: false);

        var ole = loaded.GetSheetAt(0).OleObjects.Should().ContainSingle().Subject;
        ole.ProgId.Should().Be("Package");
        ole.DisplayAsIcon.Should().BeTrue();
        ole.PreviewImageBytes.Should().Equal(PreviewBytes);
        ole.Anchor.Should().Be(new DrawingAnchorRange(
            new DrawingAnchorPoint(1, 9525 * 3, 2, 9525 * 4),
            new DrawingAnchorPoint(3, 0, 6, 9525 * 2)));
    }

    [Fact]
    public void SaveAndReload_KeepsThePreviewPicture()
    {
        var adapter = new XlsxFileAdapter();
        var loaded = LoadWithOle(modern: true);
        loaded.GetSheetAt(0).SetCell(new CellAddress(loaded.GetSheetAt(0).Id, 1, 1), new TextValue("edited"));

        using var saved = new MemoryStream();
        adapter.Save(loaded, saved);
        saved.Position = 0;
        var reloaded = adapter.Load(saved);

        var ole = reloaded.GetSheetAt(0).OleObjects.Should().ContainSingle().Subject;
        ole.PreviewImageBytes.Should().Equal(PreviewBytes);
        ole.Anchor.Should().NotBeNull();
    }

    [Fact]
    public void SaveAfterRelationshipRenumbering_KeepsEachObjectOnItsOwnEmbedding()
    {
        // The saved worksheet gets new relationship ids (the hyperlinks take rId1/rId2 first), so the
        // source oleObject ids must be remapped by target part, not rebound in document order. The
        // .pptx uses Excel's "package" relationship type for embedded Office Open XML documents.
        var workbook = new Workbook("OleRenumber");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("one"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("two"));
        sheet.Hyperlinks[new CellAddress(sheet.Id, 1, 1)] = "https://example.com/one";
        sheet.Hyperlinks[new CellAddress(sheet.Id, 2, 1)] = "https://example.com/two";
        var adapter = new XlsxFileAdapter();
        var source = new MemoryStream();
        adapter.Save(workbook, source);
        source.Position = 0;
        using (var archive = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            // Move the hyperlinks to rId1/rId2 the way another writer (Excel) numbers them; the OLE
            // objects then take rId5/rId6, which FreeX's own re-save hands to the hyperlinks.
            var sourceRels = LoadXml(archive, "xl/worksheets/_rels/sheet1.xml.rels");
            var sourceSheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
            var hyperlinkIndex = 0;
            foreach (var relationship in sourceRels.Root!.Elements(PackageRelNs + "Relationship").ToList())
            {
                var oldId = (string)relationship.Attribute("Id")!;
                var newId = "rId" + (++hyperlinkIndex);
                relationship.SetAttributeValue("Id", newId);
                foreach (var reference in sourceSheet.Descendants().Attributes(RelNs + "id").Where(id => id.Value == oldId).ToList())
                    reference.Value = newId;
            }

            ReplaceXml(archive, "xl/worksheets/_rels/sheet1.xml.rels", sourceRels);
            ReplaceXml(archive, "xl/worksheets/sheet1.xml", sourceSheet);
            AddContentTypes(archive);
            AddWorksheetRels(archive,
                ("rId5", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/package", "../embeddings/Slides1.pptx"),
                ("rId6", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/oleObject", "../embeddings/oleObject1.bin"));
            AddEntry(archive, "xl/embeddings/Slides1.pptx", Encoding.ASCII.GetBytes("pptx"));
            AddEntry(archive, "xl/embeddings/oleObject1.bin", Encoding.ASCII.GetBytes("ole"));
            var worksheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
            worksheet.Root!.Add(new XElement(
                WorksheetNs + "oleObjects",
                new XElement(WorksheetNs + "oleObject", new XAttribute("progId", "Word.Document.8"), new XAttribute("shapeId", "1025"), new XAttribute(RelNs + "id", "rId6")),
                new XElement(WorksheetNs + "oleObject", new XAttribute("progId", "PowerPoint.Show.12"), new XAttribute("shapeId", "1026"), new XAttribute(RelNs + "id", "rId5"))));
            ReplaceXml(archive, "xl/worksheets/sheet1.xml", worksheet);
        }

        source.Position = 0;
        var loaded = adapter.Load(source);
        loaded.GetSheetAt(0).SetCell(new CellAddress(loaded.GetSheetAt(0).Id, 3, 1), new TextValue("edited"));
        var saved = new MemoryStream();
        adapter.Save(loaded, saved);

        saved.Position = 0;
        using var savedArchive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true);
        var rels = LoadXml(savedArchive, "xl/worksheets/_rels/sheet1.xml.rels").Root!
            .Elements(PackageRelNs + "Relationship")
            .ToDictionary(r => (string)r.Attribute("Id")!, r => (string)r.Attribute("Target")!);
        var objects = LoadXml(savedArchive, "xl/worksheets/sheet1.xml").Root!
            .Element(WorksheetNs + "oleObjects")!
            .Elements(WorksheetNs + "oleObject")
            .ToDictionary(o => (string)o.Attribute("progId")!, o => rels[(string)o.Attribute(RelNs + "id")!]);
        objects["Word.Document.8"].Should().Be("../embeddings/oleObject1.bin");
        objects["PowerPoint.Show.12"].Should().Be("../embeddings/Slides1.pptx");
        rels.Values.Where(target => target.Contains("embeddings", StringComparison.Ordinal))
            .Should().OnlyContain(target => target.StartsWith("../embeddings/", StringComparison.Ordinal));

        saved.Position = 0;
        adapter.Load(saved).GetSheetAt(0).OleObjects.Should().HaveCount(2);
    }

    [Fact]
    public void Load_WorksheetWithoutOleObjects_HasNone()
    {
        var workbook = new Workbook("NoOle");
        workbook.AddSheet("Data");
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;

        adapter.Load(stream).GetSheetAt(0).OleObjects.Should().BeEmpty();
    }

    private static Workbook LoadWithOle(bool modern)
    {
        var workbook = new Workbook("OlePreview");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("kept"));
        var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            if (modern)
                AddModernOle(archive);
            else
                AddLegacyOle(archive);
        }

        stream.Position = 0;
        return adapter.Load(stream);
    }

    private static void AddModernOle(ZipArchive archive)
    {
        AddContentTypes(archive);
        AddWorksheetRels(archive,
            ("rIdOle", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/oleObject", "../embeddings/oleObject1.bin"),
            ("rIdPreview", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image", "../media/image1.png"));
        AddEntry(archive, "xl/embeddings/oleObject1.bin", Encoding.ASCII.GetBytes("ole"));
        AddEntry(archive, "xl/media/image1.png", PreviewBytes);

        var worksheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        worksheet.Root!.SetAttributeValue(XNamespace.Xmlns + "mc", McNs.NamespaceName);
        worksheet.Root.SetAttributeValue(XNamespace.Xmlns + "xdr", XdrNs.NamespaceName);
        worksheet.Root.Add(new XElement(
            WorksheetNs + "oleObjects",
            new XElement(
                McNs + "AlternateContent",
                new XElement(
                    McNs + "Choice",
                    new XAttribute("Requires", "x14"),
                    new XElement(
                        WorksheetNs + "oleObject",
                        new XAttribute("progId", "Word.Document.12"),
                        new XAttribute("shapeId", "1025"),
                        new XAttribute(RelNs + "id", "rIdOle"),
                        new XElement(
                            WorksheetNs + "objectPr",
                            new XAttribute("defaultSize", "0"),
                            new XAttribute(RelNs + "id", "rIdPreview"),
                            new XElement(
                                WorksheetNs + "anchor",
                                new XAttribute("moveWithCells", "1"),
                                Marker("from", 1, 9525 * 3, 2, 9525 * 4),
                                Marker("to", 5, 0, 12, 9525 * 2))))),
                new XElement(
                    McNs + "Fallback",
                    new XElement(
                        WorksheetNs + "oleObject",
                        new XAttribute("progId", "Word.Document.12"),
                        new XAttribute("shapeId", "1025"),
                        new XAttribute(RelNs + "id", "rIdOle"))))));
        ReplaceXml(archive, "xl/worksheets/sheet1.xml", worksheet);
    }

    private static void AddLegacyOle(ZipArchive archive)
    {
        AddContentTypes(archive);
        AddWorksheetRels(archive,
            ("rIdOle", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/oleObject", "../embeddings/oleObject1.bin"),
            ("rIdVml", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/vmlDrawing", "../drawings/vmlDrawing1.vml"));
        AddEntry(archive, "xl/embeddings/oleObject1.bin", Encoding.ASCII.GetBytes("ole"));
        AddEntry(archive, "xl/media/image1.png", PreviewBytes);
        const string vml = """
            <xml xmlns:v="urn:schemas-microsoft-com:vml" xmlns:o="urn:schemas-microsoft-com:office:office" xmlns:x="urn:schemas-microsoft-com:office:excel">
              <v:shape id="_x0000_s1025" type="#_x0000_t75" style="position:absolute">
                <v:imagedata o:relid="rIdImg" o:title=""/>
                <x:ClientData ObjectType="Pict"><x:Anchor>1, 3, 2, 4, 3, 0, 6, 2</x:Anchor><x:CF>Pict</x:CF></x:ClientData>
              </v:shape>
            </xml>
            """;
        AddEntry(archive, "xl/drawings/vmlDrawing1.vml", Encoding.UTF8.GetBytes(vml));
        var vmlRels = new XDocument(new XElement(
            PackageRelNs + "Relationships",
            new XElement(
                PackageRelNs + "Relationship",
                new XAttribute("Id", "rIdImg"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"),
                new XAttribute("Target", "../media/image1.png"))));
        ReplaceXml(archive, "xl/drawings/_rels/vmlDrawing1.vml.rels", vmlRels);

        var worksheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        worksheet.Root!.Add(
            new XElement(WorksheetNs + "legacyDrawing", new XAttribute(RelNs + "id", "rIdVml")),
            new XElement(
                WorksheetNs + "oleObjects",
                new XElement(
                    WorksheetNs + "oleObject",
                    new XAttribute("progId", "Package"),
                    new XAttribute("dvAspect", "DVASPECT_ICON"),
                    new XAttribute("shapeId", "1025"),
                    new XAttribute(RelNs + "id", "rIdOle"))));
        ReplaceXml(archive, "xl/worksheets/sheet1.xml", worksheet);
    }

    private static XElement Marker(string name, int col, long colOff, int row, long rowOff) =>
        new(WorksheetNs + name,
            new XElement(XdrNs + "col", col),
            new XElement(XdrNs + "colOff", colOff),
            new XElement(XdrNs + "row", row),
            new XElement(XdrNs + "rowOff", rowOff));

    private static void AddContentTypes(ZipArchive archive)
    {
        var types = LoadXml(archive, "[Content_Types].xml");
        void Default(string extension, string contentType)
        {
            if (types.Root!.Elements(ContentTypeNs + "Default").Any(e => (string?)e.Attribute("Extension") == extension))
                return;
            types.Root.AddFirst(new XElement(
                ContentTypeNs + "Default",
                new XAttribute("Extension", extension),
                new XAttribute("ContentType", contentType)));
        }

        Default("bin", "application/vnd.openxmlformats-officedocument.oleObject");
        Default("png", "image/png");
        Default("vml", "application/vnd.openxmlformats-officedocument.vmlDrawing");
        Default("pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation");
        ReplaceXml(archive, "[Content_Types].xml", types);
    }

    private static void AddWorksheetRels(ZipArchive archive, params (string Id, string Type, string Target)[] relationships)
    {
        const string path = "xl/worksheets/_rels/sheet1.xml.rels";
        var rels = archive.GetEntry(path) is not null
            ? LoadXml(archive, path)
            : new XDocument(new XElement(PackageRelNs + "Relationships"));
        foreach (var (id, type, target) in relationships)
        {
            rels.Root!.Add(new XElement(
                PackageRelNs + "Relationship",
                new XAttribute("Id", id),
                new XAttribute("Type", type),
                new XAttribute("Target", target)));
        }

        ReplaceXml(archive, path, rels);
    }

    private static XDocument LoadXml(ZipArchive archive, string path)
    {
        using var stream = archive.GetEntry(path)!.Open();
        return XDocument.Load(stream);
    }

    private static void ReplaceXml(ZipArchive archive, string path, XDocument document)
    {
        archive.GetEntry(path)?.Delete();
        using var stream = archive.CreateEntry(path).Open();
        document.Save(stream);
    }

    private static void AddEntry(ZipArchive archive, string path, byte[] bytes)
    {
        archive.GetEntry(path)?.Delete();
        using var stream = archive.CreateEntry(path).Open();
        stream.Write(bytes);
    }
}
