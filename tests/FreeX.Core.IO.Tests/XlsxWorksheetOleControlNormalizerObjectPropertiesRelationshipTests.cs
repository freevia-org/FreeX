using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Covers <c>RebindObjectPropertiesRelationships</c> in <see cref="XlsxWorksheetOleControlNormalizer"/>.
/// An OLE object's &lt;objectPr r:id&gt; names its cached preview picture (an image relationship to
/// <c>xl/media/imageN.emf</c>, as Excel writes it). Valid image ids are kept; ids that do not resolve
/// to an image part are dropped instead of being re-pointed at another part such as the sheet drawing.
/// </summary>
public sealed class XlsxWorksheetOleControlNormalizerObjectPropertiesRelationshipTests
{
    private static readonly XNamespace WorksheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    [Fact]
    public void RebindObjectPropertiesRelationships_DanglingOrNonImageIds_BindToDistinctUnusedImages()
    {
        using var package = CreatePackage(
            objectPr1RelationshipId: "rIdMissingImage",
            objectPr2RelationshipId: "rIdSheetDrawing");

        using (var archive = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true))
        {
            XlsxWorksheetOleControlNormalizer.NormalizePackage(archive);
        }

        var (firstObjectPrId, secondObjectPrId) = ReadObjectPropertiesRelationshipIds(package);

        new[] { firstObjectPrId, secondObjectPrId }.Should().BeEquivalentTo(
            ["rIdImageA", "rIdImageB"],
            "each lost preview id is rebound to its own unused image relationship, never to the sheet drawing");
        ResolveRelationshipTarget(package, "rIdSheetDrawing").Should().Be(
            "../drawings/drawing1.xml",
            "the sheet's own drawing relationship must be left alone");
    }

    [Fact]
    public void RebindObjectPropertiesRelationships_ValidImageIds_AreLeftUnchanged()
    {
        using var package = CreatePackage(
            objectPr1RelationshipId: "rIdImageA",
            objectPr2RelationshipId: "rIdImageB");

        using (var archive = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true))
        {
            XlsxWorksheetOleControlNormalizer.NormalizePackage(archive);
        }

        var (firstObjectPrId, secondObjectPrId) = ReadObjectPropertiesRelationshipIds(package);

        firstObjectPrId.Should().Be("rIdImageA");
        secondObjectPrId.Should().Be("rIdImageB");
        ResolveRelationshipTarget(package, firstObjectPrId!).Should().Be("../media/image1.emf");
        ResolveRelationshipTarget(package, secondObjectPrId!).Should().Be("../media/image2.emf");
    }

    private static MemoryStream CreatePackage(string objectPr1RelationshipId, string objectPr2RelationshipId)
    {
        var worksheetXml = $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <oleObjects>
                <oleObject r:id="rIdOle1" shapeId="1025">
                  <objectPr r:id="{objectPr1RelationshipId}" />
                </oleObject>
                <oleObject r:id="rIdOle2" shapeId="1026">
                  <objectPr r:id="{objectPr2RelationshipId}" />
                </oleObject>
              </oleObjects>
            </worksheet>
            """;

        var worksheetRelationshipsXml = XlsxPackageTestFixtures.RelationshipsXml(
            XlsxPackageTestFixtures.Relationship(
                "rIdOle1",
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/oleObject",
                "../embeddings/oleObject1.bin"),
            XlsxPackageTestFixtures.Relationship(
                "rIdOle2",
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/oleObject",
                "../embeddings/oleObject2.bin"),
            XlsxPackageTestFixtures.Relationship(
                "rIdImageA",
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image",
                "../media/image1.emf"),
            XlsxPackageTestFixtures.Relationship(
                "rIdImageB",
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image",
                "../media/image2.emf"),
            XlsxPackageTestFixtures.Relationship(
                "rIdSheetDrawing",
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing",
                "../drawings/drawing1.xml"));

        const string drawingXml = """<xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" />""";

        return XlsxPackageTestFixtures.CreatePackage(
            ("xl/worksheets/sheet1.xml", worksheetXml),
            ("xl/worksheets/_rels/sheet1.xml.rels", worksheetRelationshipsXml),
            ("xl/embeddings/oleObject1.bin", "OLE1"),
            ("xl/embeddings/oleObject2.bin", "OLE2"),
            ("xl/drawings/drawing1.xml", drawingXml),
            ("xl/media/image1.emf", "EMF1"),
            ("xl/media/image2.emf", "EMF2"));
    }

    private static (string? First, string? Second) ReadObjectPropertiesRelationshipIds(MemoryStream package)
    {
        package.Position = 0;
        using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        var worksheetXml = XlsxPackageTestFixtures.LoadPackageXml(archive, "xl/worksheets/sheet1.xml");
        var oleObjects = worksheetXml.Root!.Element(WorksheetNs + "oleObjects")!.Elements(WorksheetNs + "oleObject").ToList();
        oleObjects.Should().HaveCount(2);

        var first = oleObjects[0].Element(WorksheetNs + "objectPr")?.Attribute(RelNs + "id")?.Value;
        var second = oleObjects[1].Element(WorksheetNs + "objectPr")?.Attribute(RelNs + "id")?.Value;
        return (first, second);
    }

    private static string? ResolveRelationshipTarget(MemoryStream package, string relationshipId)
    {
        package.Position = 0;
        using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        var relationshipsXml = XlsxPackageTestFixtures.LoadPackageXml(archive, "xl/worksheets/_rels/sheet1.xml.rels");
        return relationshipsXml.Root!
            .Elements(PackageRelNs + "Relationship")
            .Where(relationship => relationship.Attribute("Id")?.Value == relationshipId)
            .Select(relationship => relationship.Attribute("Target")?.Value)
            .SingleOrDefault();
    }
}
