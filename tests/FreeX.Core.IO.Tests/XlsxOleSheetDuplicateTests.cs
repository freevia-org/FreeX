using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxOleSheetDuplicateTests
{
    private static readonly XNamespace SheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DuplicateImportedObject_ThenDuplicateAndDeleteSource_RestoresEachCopy(bool withDrawing)
    {
        using var source = XlsxOleObjectVisibilityTests.CreateWorkbook(withDrawing);
        using (var sourceArchive = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            const string secondSheet = "xl/worksheets/sheet2.xml";
            var relsPath = XlsxPackagePath.GetRelationshipPartPath(secondSheet);
            var rels = XlsxPackageXmlEditor.LoadXml(sourceArchive.GetEntry(relsPath)!);
            rels.Root!.Elements(PackageNs + "Relationship").Single(r => (string?)r.Attribute("Id") == "rIdOle")
                .SetAttributeValue("Target", "../embeddings/otherOle.bin");
            using (var stream = sourceArchive.CreateEntry("xl/embeddings/otherOle.bin").Open())
                stream.Write("other payload"u8);
            XlsxPackageXmlEditor.ReplaceXml(sourceArchive, relsPath, rels);
        }
        source.Position = 0;
        var adapter = new XlsxFileAdapter();
        var workbook = adapter.Load(source);
        var original = workbook.GetSheetAt(0);
        var context = new CommandContext(workbook);
        new DuplicateSheetCommand(original.Id).Apply(context).Success.Should().BeTrue();
        var firstCopy = workbook.GetSheetAt(1);
        new DuplicateSheetCommand(firstCopy.Id).Apply(context).Success.Should().BeTrue();
        var secondCopy = workbook.GetSheetAt(2);
        workbook.RemoveSheet(original.Id).Should().BeTrue();

        using var saved = new MemoryStream();
        adapter.Save(workbook, saved);
        foreach (var copy in new[] { firstCopy, secondCopy })
            copy.OleObjects.Single().SourceCapsule!.VmlShapeXml.Should().NotBeNull();
        saved.Position = 0;
        var reloaded = adapter.Load(saved);
        reloaded.GetSheetAt(0).Name.Should().Be(firstCopy.Name);
        reloaded.GetSheetAt(1).Name.Should().Be(secondCopy.Name);
        foreach (var sheet in reloaded.Sheets)
            sheet.OleObjects.Should().ContainSingle().Which.ShapeId.Should().Be(1025);

        foreach (var copy in new[] { firstCopy, secondCopy })
            copy.OleObjects.Single().SourceCapsule!.VmlShapeXml.Should().NotBeNull();
        saved.Position = 0;
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true);
        var vmlPaths = new List<string>();
        var payloadPaths = new List<string>();
        foreach (var sheet in reloaded.Sheets)
        {
            var path = XlsxWorkbookWorksheetPathMap.TryCreate(archive)!.SheetPathsByName[sheet.Name];
            var worksheet = XlsxPackageXmlEditor.LoadXml(archive.GetEntry(path)!);
            var rels = XlsxPackageXmlEditor.LoadXml(archive.GetEntry(XlsxPackagePath.GetRelationshipPartPath(path))!);
            var ole = worksheet.Root!.Element(SheetNs + "oleObjects")!.Descendants(SheetNs + "oleObject").Single();
            var payloadId = (string)ole.Attribute(RelNs + "id")!;
            var vmlId = (string)worksheet.Root.Element(SheetNs + "legacyDrawing")!.Attribute(RelNs + "id")!;
            string Resolve(string id)
            {
                var relationship = rels.Root!.Elements(PackageNs + "Relationship").SingleOrDefault(r => (string?)r.Attribute("Id") == id)
                    ?? throw new InvalidDataException($"Missing {id} in {path}: {rels}");
                return XlsxPackagePath.ResolveRelationshipTarget(path, (string)relationship.Attribute("Target")!);
            }
            var payloadPath = Resolve(payloadId);
            payloadPaths.Add(payloadPath);
            using var payload = archive.GetEntry(payloadPath)!.Open();
            using var bytes = new MemoryStream();
            payload.CopyTo(bytes);
            bytes.ToArray().Should().Equal(sheet.Name == "Second" ? "other payload"u8.ToArray() : "payload"u8.ToArray());
            vmlPaths.Add(Resolve(vmlId));
        }
        vmlPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count().Should().Be(vmlPaths.Count);
        payloadPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count().Should().Be(payloadPaths.Count, string.Join(", ", payloadPaths));
    }

    private sealed class CommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId sheetId) => Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException();
    }
}
