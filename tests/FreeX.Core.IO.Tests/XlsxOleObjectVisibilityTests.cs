using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxOleObjectVisibilityTests
{
    private static readonly XNamespace SheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace VmlNs = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace ExcelNs = "urn:schemas-microsoft-com:office:excel";
    private const string SheetPath = "xl/worksheets/sheet1.xml";
    private const string RelsPath = "xl/worksheets/_rels/sheet1.xml.rels";
    private const string DrawingPath = "xl/drawings/drawing1.xml";
    private const string VmlPath = "xl/drawings/vmlDrawing1.vml";

    [Fact]
    public void Save_SharedDrawingAndVml_ChangesOnlyTheSelectedWorksheetAndCanShowAgain()
    {
        using var stream = CreateWorkbook();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var root = Read(archive, SheetPath).Root!;
            var rels = Read(archive, RelsPath);
            var beforeDrawing = Read(archive, DrawingPath).ToString();
            var beforeVml = Read(archive, VmlPath).ToString();
            var item = new OleObjectModel { ShapeId = 1025, IsVisible = false };

            var initial = Resolve(archive, root, rels).Find(item.ShapeId);
            initial.CanSet.Should().BeTrue();
            initial.IsVisible.Should().BeTrue();
            XlsxOleObjectVisibility.Save(archive, SheetPath, root, rels, item);

            var drawingPath = Target(rels, "rIdDrawing");
            var vmlPath = Target(rels, "rIdVml");
            drawingPath.Should().NotBe(DrawingPath);
            vmlPath.Should().NotBe(VmlPath);
            Read(archive, DrawingPath).ToString().Should().Be(beforeDrawing);
            Read(archive, VmlPath).ToString().Should().Be(beforeVml);
            var properties = Read(archive, drawingPath).Descendants(DrawingNs + "cNvPr").Single();
            ((string?)properties.Attribute("hidden")).Should().Be("1");
            ((string?)properties.Attribute("name")).Should().Be("Object 1");
            var style = (string)Read(archive, vmlPath).Descendants(VmlNs + "shape")
                .Single(shape => (string?)shape.Attribute("id") == "_x0000_s1025").Attribute("style")!;
            style.Should().Contain("position:absolute").And.Contain("visibility:hidden");
            archive.GetEntry(XlsxPackagePath.GetRelationshipPartPath(drawingPath)).Should().NotBeNull();
            archive.GetEntry(XlsxPackagePath.GetRelationshipPartPath(vmlPath)).Should().NotBeNull();

            Resolve(archive, root, rels).Find(item.ShapeId).IsVisible.Should().BeFalse();
            item.IsVisible = true;
            XlsxOleObjectVisibility.Save(archive, SheetPath, root, rels, item);
            Target(rels, "rIdDrawing").Should().Be(drawingPath);
            Target(rels, "rIdVml").Should().Be(vmlPath);
            Resolve(archive, root, rels).Find(item.ShapeId).IsVisible.Should().BeTrue();
        }
    }

    [Fact]
    public void Save_ConflictingCompatibilityBranches_RefusesWithoutChangingParts()
    {
        using var stream = CreateWorkbook();
        using var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true);
        var drawing = Read(archive, DrawingPath);
        drawing.Descendants(DrawingNs + "cNvPr").Single().SetAttributeValue("hidden", "1");
        XlsxPackageXmlEditor.ReplaceXml(archive, DrawingPath, drawing);
        var root = Read(archive, SheetPath).Root!;
        var rels = Read(archive, RelsPath);
        var state = Resolve(archive, root, rels).Find(1025);
        state.IsVisible.Should().BeFalse();
        state.CanSet.Should().BeFalse();
        Action save = () => XlsxOleObjectVisibility.Save(archive, SheetPath, root, rels,
            new OleObjectModel { ShapeId = 1025, IsVisible = true });
        save.Should().Throw<InvalidDataException>();
        Target(rels, "rIdDrawing").Should().Be(DrawingPath);
        Target(rels, "rIdVml").Should().Be(VmlPath);
    }

    [Fact]
    public void Save_UnrelatedDrawingWithSameNumericId_RefusesRatherThanHidingIt()
    {
        using var stream = CreateWorkbook();
        using var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true);
        var drawing = Read(archive, DrawingPath);
        drawing.Descendants(DrawingNs + "cNvPr").Single().RemoveNodes();
        XlsxPackageXmlEditor.ReplaceXml(archive, DrawingPath, drawing);
        var root = Read(archive, SheetPath).Root!;
        var rels = Read(archive, RelsPath);
        Resolve(archive, root, rels).Find(1025).CanSet.Should().BeFalse();
        Action save = () => XlsxOleObjectVisibility.Save(archive, SheetPath, root, rels,
            new OleObjectModel { ShapeId = 1025, IsVisible = false });
        save.Should().Throw<InvalidDataException>();
        ((string?)Read(archive, DrawingPath).Descendants(DrawingNs + "cNvPr").Single().Attribute("hidden"))
            .Should().BeNull();
    }

    [Fact]
    public void SaveAndReload_LegacyObjectVisibilityToggle_PreservesPayloadAndOtherWorksheet()
    {
        using var source = CreateWorkbook(withDrawing: false);
        var adapter = new XlsxFileAdapter();
        source.Position = 0;
        var workbook = adapter.Load(source);
        var item = workbook.GetSheetAt(0).OleObjects.Should().ContainSingle().Subject;
        item.CanSetVisibility.Should().BeTrue();
        item.IsVisible.Should().BeTrue();
        item.IsVisible = false;
        item.IsVisibilityDirty = true;
        using var hidden = new MemoryStream();
        adapter.Save(workbook, hidden);
        item.IsVisibilityDirty.Should().BeFalse();
        hidden.Position = 0;
        var reloaded = adapter.Load(hidden);
        var hiddenItem = reloaded.GetSheetAt(0).OleObjects.Should().ContainSingle().Subject;
        hiddenItem.IsVisible.Should().BeFalse();
        reloaded.GetSheetAt(1).OleObjects.Should().ContainSingle().Subject.IsVisible.Should().BeTrue();

        hiddenItem.IsVisible = true;
        hiddenItem.IsVisibilityDirty = true;
        using var shown = new MemoryStream();
        adapter.Save(reloaded, shown);
        shown.Position = 0;
        var restored = adapter.Load(shown);
        restored.GetSheetAt(0).OleObjects.Should().ContainSingle().Subject.IsVisible.Should().BeTrue();
        restored.GetSheetAt(1).OleObjects.Should().ContainSingle().Subject.IsVisible.Should().BeTrue();
        shown.Position = 0;
        using var archive = new ZipArchive(shown, ZipArchiveMode.Read, leaveOpen: true);
        using var payload = archive.GetEntry("xl/embeddings/oleObject1.bin")!.Open();
        using var bytes = new MemoryStream();
        payload.CopyTo(bytes);
        bytes.ToArray().Should().Equal(Encoding.ASCII.GetBytes("payload"));
    }

    private static XlsxOleObjectVisibility Resolve(ZipArchive archive, XElement root, XDocument rels) =>
        XlsxOleObjectVisibility.Load(archive, root, id => Target(rels, id));

    private static string Target(XDocument rels, string id)
    {
        var target = (string)rels.Root!.Elements(PackageNs + "Relationship")
            .Single(rel => (string?)rel.Attribute("Id") == id).Attribute("Target")!;
        return XlsxPackagePath.ResolveRelationshipTarget(SheetPath, target);
    }

    internal static MemoryStream CreateWorkbook(bool withDrawing = true)
    {
        var workbook = new Workbook("Visibility");
        workbook.AddSheet("First");
        workbook.AddSheet("Second");
        var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            XlsxPackageXmlEditor.EnsureDefaultContentType(archive, "bin", "application/vnd.openxmlformats-officedocument.oleObject");
            XlsxPackageXmlEditor.EnsureDefaultContentType(archive, "vml", "application/vnd.openxmlformats-officedocument.vmlDrawing");
            Write(archive, "xl/embeddings/oleObject1.bin", Encoding.ASCII.GetBytes("payload"));
            Write(archive, VmlPath, Encoding.UTF8.GetBytes("""
                <xml xmlns:v="urn:schemas-microsoft-com:vml">
                  <v:shape id="_x0000_s1025" style="position:absolute;visibility:inherit" />
                  <v:shape id="_x0000_s1026" style="position:absolute;visibility:hidden" />
                </xml>
                """));
            if (withDrawing)
            {
                XlsxPackageXmlEditor.EnsureSpecificContentType(archive, "/" + DrawingPath,
                    "application/vnd.openxmlformats-officedocument.drawing+xml");
                Write(archive, DrawingPath, Encoding.UTF8.GetBytes("""
                    <xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing"
                              xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
                              xmlns:a14="http://schemas.microsoft.com/office/drawing/2010/main">
                      <xdr:twoCellAnchor>
                        <xdr:from><xdr:col>0</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>0</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>
                        <xdr:to><xdr:col>2</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>3</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>
                        <xdr:sp><xdr:nvSpPr><xdr:cNvPr id="1025" name="Object 1">
                          <a:extLst><a:ext uri="compat"><a14:compatExt spid="_x0000_s1025" /></a:ext></a:extLst>
                        </xdr:cNvPr><xdr:cNvSpPr /></xdr:nvSpPr><xdr:spPr /></xdr:sp>
                        <xdr:clientData />
                      </xdr:twoCellAnchor>
                    </xdr:wsDr>
                    """));
                Write(archive, XlsxPackagePath.GetRelationshipPartPath(DrawingPath),
                    Encoding.UTF8.GetBytes(new XDocument(new XElement(PackageNs + "Relationships")).ToString()));
            }
            Write(archive, XlsxPackagePath.GetRelationshipPartPath(VmlPath),
                Encoding.UTF8.GetBytes(new XDocument(new XElement(PackageNs + "Relationships")).ToString()));
            for (var index = 1; index <= 2; index++)
            {
                var path = $"xl/worksheets/sheet{index}.xml";
                var root = Read(archive, path);
                root.Root!.Add(new XElement(SheetNs + "legacyDrawing", new XAttribute(RelNs + "id", "rIdVml")));
                if (withDrawing)
                    root.Root.Add(new XElement(SheetNs + "drawing", new XAttribute(RelNs + "id", "rIdDrawing")));
                root.Root.Add(new XElement(SheetNs + "oleObjects", new XElement(SheetNs + "oleObject",
                    new XAttribute("progId", "Package"), new XAttribute("shapeId", "1025"), new XAttribute(RelNs + "id", "rIdOle"))));
                XlsxPackageXmlEditor.ReplaceXml(archive, path, root);
                var rels = new XDocument(new XElement(PackageNs + "Relationships",
                    Relationship("rIdVml", "vmlDrawing", "../drawings/vmlDrawing1.vml"),
                    Relationship("rIdOle", "oleObject", "../embeddings/oleObject1.bin")));
                if (withDrawing)
                    rels.Root!.Add(Relationship("rIdDrawing", "drawing", "../drawings/drawing1.xml"));
                XlsxPackageXmlEditor.ReplaceXml(archive, XlsxPackagePath.GetRelationshipPartPath(path), rels);
            }
        }
        stream.Position = 0;
        return stream;
    }

    private static XElement Relationship(string id, string type, string target) =>
        new(PackageNs + "Relationship", new XAttribute("Id", id),
            new XAttribute("Type", RelNs.NamespaceName + "/" + type), new XAttribute("Target", target));

    private static XDocument Read(ZipArchive archive, string path) =>
        XlsxPackageXmlEditor.LoadXml(archive.GetEntry(path)!);

    private static void Write(ZipArchive archive, string path, byte[] bytes)
    {
        using var target = archive.CreateEntry(path).Open();
        target.Write(bytes);
    }
}
