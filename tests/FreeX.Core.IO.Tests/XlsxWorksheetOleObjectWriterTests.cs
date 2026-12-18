using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using FluentAssertions;
using FreeX.Core.Commands;
using NPOI.HPSF;
using NPOI.POIFS.FileSystem;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxWorksheetOleObjectWriterTests
{
    private static readonly byte[] PreviewPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/p9sAAAAASUVORK5CYII=");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Save_AuthorsPackagePayloadAndAnchoredPreviewThatReloads(bool displayAsIcon)
    {
        byte[] sourceFile = [0, 1, 2, 3, 0xFE, 0xFF];
        var workbook = new Workbook("OleInsertTest");
        var sheet = workbook.AddSheet("Data");
        sheet.OleObjects.Add(new OleObjectModel
        {
            ProgId = OlePackagePayloadBuilder.ProgId,
            FileName = "sample.dat",
            EmbeddedPackageBytes = OlePackagePayloadBuilder.Create("sample.dat", "sample.dat", sourceFile),
            PreviewImageBytes = PreviewPng,
            PreviewContentType = "image/png",
            DisplayAsIcon = displayAsIcon,
            Anchor = new DrawingAnchorRange(
                new DrawingAnchorPoint(0, 0, 0, 0),
                new DrawingAnchorPoint(2, 0, 3, 0)),
        });

        var adapter = new XlsxFileAdapter();
        using var saved = new MemoryStream();
        adapter.Save(workbook, saved);
        using (var validationStream = new MemoryStream(saved.ToArray(), writable: false))
        using (var document = SpreadsheetDocument.Open(validationStream, false))
        {
            var errors = new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(document)
                .Where(error => error.ErrorType == ValidationErrorType.Schema)
                .Select(error => $"{error.Description} @ {error.Path?.XPath}")
                .ToArray();
            errors.Should().BeEmpty();
        }
        saved.Position = 0;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            var olePath = archive.Entries.Single(entry => entry.FullName.StartsWith("xl/embeddings/freexOleObject", StringComparison.Ordinal)).FullName;
            var previewPath = archive.Entries.Single(entry => entry.FullName.StartsWith("xl/media/freexOlePreview", StringComparison.Ordinal)).FullName;
            using var olePart = archive.GetEntry(olePath)!.Open();
            using var oleBytes = new MemoryStream();
            olePart.CopyTo(oleBytes);
            var cfb = new POIFSFileSystem(new MemoryStream(oleBytes.ToArray(), writable: false));
            var package = Ole10Native.CreateFromEmbeddedOleObject(cfb);
            package.Label.Should().Be("sample.dat");
            package.DataBuffer.Should().Equal(sourceFile);

            var worksheet = XlsxPackageXmlEditor.LoadXml(archive.GetEntry("xl/worksheets/sheet1.xml")!);
            var worksheetNs = worksheet.Root!.Name.Namespace;
            var relNs = (XNamespace)"http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            var drawingNs = (XNamespace)"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
            var ole = worksheet.Root.Element(worksheetNs + "oleObjects")!.Element(worksheetNs + "oleObject")!;
            var oleRelId = (string)ole.Attribute(relNs + "id")!;
            var imageRelId = (string)ole.Element(worksheetNs + "objectPr")!.Attribute(relNs + "id")!;
            ole.Attribute("progId")!.Value.Should().Be("Package");
            ole.Attribute("dvAspect")!.Value.Should().Be(displayAsIcon ? "DVASPECT_ICON" : "DVASPECT_CONTENT");
            worksheet.Root.Element(worksheetNs + "oleObjects")!.Element(worksheetNs + "oleObject")!
                .Element(worksheetNs + "objectPr")!.Element(worksheetNs + "anchor")!
                .Element(worksheetNs + "to")!.Element(drawingNs + "row")!.Value.Should().Be("3");

            var rels = XlsxPackageXmlEditor.LoadXml(archive.GetEntry("xl/worksheets/_rels/sheet1.xml.rels")!);
            var packageRelNs = rels.Root!.Name.Namespace;
            rels.Root.Elements(packageRelNs + "Relationship").Single(rel => (string?)rel.Attribute("Id") == oleRelId)
                .Attribute("Target")!.Value.Should().Be("../embeddings/freexOleObject1.bin");
            rels.Root.Elements(packageRelNs + "Relationship").Single(rel => (string?)rel.Attribute("Id") == imageRelId)
                .Attribute("Target")!.Value.Should().Be("../media/freexOlePreview1.png");
            archive.GetEntry(previewPath).Should().NotBeNull();
        }

        saved.Position = 0;
        var loaded = adapter.Load(saved);
        var loadedOle = loaded.GetSheetAt(0).OleObjects.Should().ContainSingle().Subject;
        loadedOle.ProgId.Should().Be("Package");
        loadedOle.DisplayAsIcon.Should().Be(displayAsIcon);
        loadedOle.Anchor!.To.Row.Should().Be(3);
        loadedOle.PreviewImageBytes.Should().Equal(PreviewPng);
        loadedOle.FileName.Should().Be("sample.dat");
        loadedOle.IsSourceLoaded.Should().BeTrue();
        loadedOle.EmbeddedPackageBytes.Should().BeNull("imported payloads are read on demand");
        XlsxFileAdapter.TryReadOlePackage(loaded, loadedOle, out var loadedPayload).Should().BeTrue();
        OlePackagePayloadBuilder.TryExtract(loadedPayload, out var loadedName, out var loadedFile).Should().BeTrue();
        loadedName.Should().Be("sample.dat");
        loadedFile.Should().Equal(sourceFile);
        loadedOle.IsLinked = true;
        XlsxFileAdapter.TryReadOlePackage(loaded, loadedOle, out _).Should().BeFalse();
        loadedOle.IsLinked = false;
        loadedOle.ProgId = "Word.Document.12";
        XlsxFileAdapter.TryReadOlePackage(loaded, loadedOle, out _).Should().BeFalse();
        loadedOle.ProgId = OlePackagePayloadBuilder.ProgId;

        new DuplicateSheetCommand(loaded.GetSheetAt(0).Id, "Copy").Apply(new TestCommandContext(loaded)).Success.Should().BeTrue();
        var copiedOle = loaded.GetSheetAt(1).OleObjects.Should().ContainSingle().Subject;
        XlsxFileAdapter.TryReadOlePackage(loaded, copiedOle, out var copiedPayload).Should().BeTrue();
        copiedPayload.Should().Equal(loadedPayload!);

        loaded.GetSheetAt(0).SetCell(new CellAddress(loaded.GetSheetAt(0).Id, 1, 1), new TextValue("edited"));
        using var resaved = new MemoryStream();
        adapter.Save(loaded, resaved);
        resaved.Position = 0;
        var reloadedBook = adapter.Load(resaved);
        var reloaded = reloadedBook.GetSheetAt(0).OleObjects.Should().ContainSingle().Subject;
        XlsxFileAdapter.TryReadOlePackage(reloadedBook, reloaded, out var reloadedPayload).Should().BeTrue();
        reloadedPayload.Should().Equal(loadedPayload!);
        OlePackagePayloadBuilder.TryExtract(reloadedPayload, out _, out var reloadedFile).Should().BeTrue();
        reloadedFile.Should().Equal(sourceFile);
        var reloadedCopy = reloadedBook.GetSheetAt(1).OleObjects.Should().ContainSingle().Subject;
        XlsxFileAdapter.TryReadOlePackage(reloadedBook, reloadedCopy, out var copiedReloadedPayload).Should().BeTrue();
        copiedReloadedPayload.Should().Equal(loadedPayload!);
    }

    [Fact]
    public void DeleteLoadedPackage_RemovesObjectAndKeepsOtherPackages()
    {
        var adapter = new XlsxFileAdapter();
        var original = new Workbook("OleDeleteTest");
        var sheet = original.AddSheet("Data");
        for (var index = 0; index < 2; index++)
        {
            sheet.OleObjects.Add(new OleObjectModel
            {
                ProgId = "Package",
                FileName = $"sample{index}.dat",
                EmbeddedPackageBytes = OlePackagePayloadBuilder.Create($"sample{index}.dat", $"sample{index}.dat", [1, 2, 3]),
                PreviewImageBytes = PreviewPng,
                PreviewContentType = "image/png",
                DisplayAsIcon = true,
                Anchor = new DrawingAnchorRange(new DrawingAnchorPoint((uint)index, 0, 0, 0), new DrawingAnchorPoint((uint)(index + 1), 0, 2, 0)),
            });
        }
        using var source = new MemoryStream();
        adapter.Save(original, source);
        source.Position = 0;
        var loaded = adapter.Load(source);
        var loadedSheet = loaded.GetSheetAt(0);
        var removed = loadedSheet.OleObjects[0];
        loadedSheet.OleObjects.Remove(removed);
        loadedSheet.DeletedOleObjectShapeIds.Add(removed.ShapeId!.Value);
        using var result = new MemoryStream();
        adapter.Save(loaded, result);
        result.Position = 0;
        var reloaded = adapter.Load(result);
        reloaded.GetSheetAt(0).OleObjects.Should().ContainSingle()
            .Which.FileName.Should().Be("sample1.dat");
        result.Position = 0;
        using var archive = new ZipArchive(result, ZipArchiveMode.Read);
        archive.Entries.Count(entry => entry.FullName.StartsWith("xl/embeddings/freexOleObject", StringComparison.Ordinal))
            .Should().Be(1);
    }

    [Fact]
    public void InsertUndoRedoAcrossSaves_DoesNotResurrectOrDuplicatePackage()
    {
        var adapter = new XlsxFileAdapter();
        var initial = new Workbook("OleHistoryTest");
        initial.AddSheet("Data");
        using var initialFile = new MemoryStream();
        adapter.Save(initial, initialFile);
        initialFile.Position = 0;
        var workbook = adapter.Load(initialFile);
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var command = new InsertOleObjectCommand(
            sheet.Id, new CellAddress(sheet.Id, 1, 1),
            new DrawingAnchorRange(new DrawingAnchorPoint(0, 0, 0, 0), new DrawingAnchorPoint(2, 0, 3, 0)),
            "sample.dat", OlePackagePayloadBuilder.Create("sample.dat", "sample.dat", [1, 2, 3]), PreviewPng);

        command.Apply(context).Success.Should().BeTrue();
        command.Apply(context).IsNoOp.Should().BeTrue();
        CountPackages(adapter, workbook).Should().Be(1);
        CountPackages(adapter, workbook).Should().Be(1);
        command.Revert(context);
        CountPackages(adapter, workbook).Should().Be(0);
        command.Apply(context).Success.Should().BeTrue();
        CountPackages(adapter, workbook).Should().Be(1);
    }

    [Fact]
    public void DeleteLoadedObject_SaveUndoSave_RestoresOriginalPackageAndRelationships()
    {
        var adapter = new XlsxFileAdapter();
        using var source = CreatePackageWorkbook(adapter);
        var workbook = adapter.Load(source);
        var sheet = workbook.GetSheetAt(0);
        var item = sheet.OleObjects.Single();
        var context = new TestCommandContext(workbook);
        var command = new DeleteDrawingObjectCommand(sheet.Id, SelectionPaneObjectKind.OleObject, item.Id);
        command.Apply(context).Success.Should().BeTrue();
        using var deleted = new MemoryStream();
        adapter.Save(workbook, deleted);
        deleted.Position = 0;
        adapter.Load(deleted).GetSheetAt(0).OleObjects.Should().BeEmpty();
        item.SourceCapsule.Should().NotBeNull();

        command.Revert(context);
        using var restored = new MemoryStream();
        adapter.Save(workbook, restored);
        restored.Position = 0;
        var reloaded = adapter.Load(restored).GetSheetAt(0).OleObjects.Should().ContainSingle().Subject;
        reloaded.FileName.Should().Be("sample.dat");
        reloaded.PreviewImageBytes.Should().Equal(PreviewPng);
        using var originalArchive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        using var restoredArchive = new ZipArchive(restored, ZipArchiveMode.Read, leaveOpen: true);
        ReadRelatedPayload(restoredArchive).Should().Equal(ReadRelatedPayload(originalArchive));
        CountPackages(adapter, workbook).Should().Be(1);

        command.Apply(context).Success.Should().BeTrue();
        CountPackages(adapter, workbook).Should().Be(0);
        command.Revert(context);
        CountPackages(adapter, workbook).Should().Be(1);
    }

    [Fact]
    public void DeleteLinkedObject_SaveUndoSave_PreservesExternalRelationship()
    {
        var adapter = new XlsxFileAdapter();
        using var source = CreatePackageWorkbook(adapter);
        XNamespace sheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace packageNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        using (var archive = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var worksheet = XlsxPackageXmlEditor.LoadXml(archive.GetEntry("xl/worksheets/sheet1.xml")!);
            var ole = worksheet.Descendants(sheetNs + "oleObject").Single();
            var id = (string)ole.Attribute(relNs + "id")!;
            ole.SetAttributeValue("link", "linked");
            XlsxPackageXmlEditor.ReplaceXml(archive, "xl/worksheets/sheet1.xml", worksheet);
            var path = "xl/worksheets/_rels/sheet1.xml.rels";
            var rels = XlsxPackageXmlEditor.LoadXml(archive.GetEntry(path)!);
            var relationship = rels.Root!.Elements(packageNs + "Relationship").Single(rel => (string?)rel.Attribute("Id") == id);
            relationship.SetAttributeValue("Target", "https://example.invalid/object.bin");
            relationship.SetAttributeValue("TargetMode", "External");
            XlsxPackageXmlEditor.ReplaceXml(archive, path, rels);
        }
        source.Position = 0;
        var workbook = adapter.Load(source);
        var sheet = workbook.GetSheetAt(0);
        var item = sheet.OleObjects.Single();
        var context = new TestCommandContext(workbook);
        var command = new DeleteDrawingObjectCommand(sheet.Id, SelectionPaneObjectKind.OleObject, item.Id);
        command.Apply(context).Success.Should().BeTrue();
        using var deleted = new MemoryStream();
        adapter.Save(workbook, deleted);
        command.Revert(context);
        using var restored = new MemoryStream();
        adapter.Save(workbook, restored);
        restored.Position = 0;
        using var result = new ZipArchive(restored, ZipArchiveMode.Read);
        var resultSheet = XlsxPackageXmlEditor.LoadXml(result.GetEntry("xl/worksheets/sheet1.xml")!);
        var resultId = (string)resultSheet.Descendants(sheetNs + "oleObject").Single().Attribute(relNs + "id")!;
        var resultRels = XlsxPackageXmlEditor.LoadXml(result.GetEntry("xl/worksheets/_rels/sheet1.xml.rels")!);
        var resultRel = resultRels.Root!.Elements(packageNs + "Relationship").Single(rel => (string?)rel.Attribute("Id") == resultId);
        ((string?)resultRel.Attribute("Target")).Should().Be("https://example.invalid/object.bin");
        ((string?)resultRel.Attribute("TargetMode")).Should().Be("External");
    }

    [Fact]
    public void SharedLegacyDrawing_CopyOnWrite_PreservesOtherWorksheetAndImageRelationships()
    {
        XNamespace packageNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        const string vmlPath = "xl/drawings/vmlDrawing1.vml";
        const string vmlRelsPath = "xl/drawings/_rels/vmlDrawing1.vml.rels";
        const string target = "../drawings/vmlDrawing1.vml";
        var worksheetRels = new XDocument(new XElement(packageNs + "Relationships",
            new XElement(packageNs + "Relationship", new XAttribute("Id", "rId1"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/vmlDrawing"),
                new XAttribute("Target", target))));
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteText(archive, "[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\" />");
            WriteText(archive, vmlPath, "<xml xmlns:v=\"urn:schemas-microsoft-com:vml\"><v:shape id=\"_x0000_s1025\" /></xml>");
            WriteText(archive, vmlRelsPath, "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\" />");
            WriteText(archive, "xl/worksheets/_rels/sheet2.xml.rels", worksheetRels.ToString());
        }
        stream.Position = 0;
        using var updated = new ZipArchive(stream, ZipArchiveMode.Update);
        var privatePath = XlsxWorksheetOleObjectWriter.EnsurePrivateVmlPart(
            updated, "xl/worksheets/sheet1.xml", worksheetRels, "rId1", vmlPath);
        privatePath.Should().NotBe(vmlPath);
        updated.GetEntry(vmlPath).Should().NotBeNull();
        updated.GetEntry(privatePath).Should().NotBeNull();
        updated.GetEntry(XlsxPackagePath.GetRelationshipPartPath(privatePath)).Should().NotBeNull();
        var other = XlsxPackageXmlEditor.LoadXml(updated.GetEntry("xl/worksheets/_rels/sheet2.xml.rels")!);
        ((string?)other.Root!.Element(packageNs + "Relationship")!.Attribute("Target")).Should().Be(target);
        ((string?)worksheetRels.Root!.Element(packageNs + "Relationship")!.Attribute("Target"))
            .Should().Be(XlsxPackagePath.GetRelationshipTarget("xl/worksheets/sheet1.xml", privatePath));
    }

    [Fact]
    public void MoveLoadedObject_SaveUndoSave_PreservesPayloadAndUpdatesAnchor()
    {
        var adapter = new XlsxFileAdapter();
        using var source = CreatePackageWorkbook(adapter);
        var workbook = adapter.Load(source);
        var item = workbook.GetSheetAt(0).OleObjects.Single();
        var originalAnchor = item.Anchor!;
        var movedAnchor = new DrawingAnchorRange(
            new DrawingAnchorPoint(3, 9525, 4, 19050),
            new DrawingAnchorPoint(6, 28575, 8, 38100));
        item.Anchor = movedAnchor;
        item.IsAnchorDirty = true;
        using var moved = new MemoryStream();
        adapter.Save(workbook, moved);
        item.IsAnchorDirty.Should().BeFalse();
        moved.Position = 0;
        adapter.Load(moved).GetSheetAt(0).OleObjects.Single().Anchor.Should().Be(movedAnchor);
        using (var originalArchive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true))
        using (var movedArchive = new ZipArchive(moved, ZipArchiveMode.Read, leaveOpen: true))
            ReadRelatedPayload(movedArchive).Should().Equal(ReadRelatedPayload(originalArchive));

        item.Anchor = originalAnchor;
        item.IsAnchorDirty = true;
        using var undone = new MemoryStream();
        adapter.Save(workbook, undone);
        undone.Position = 0;
        adapter.Load(undone).GetSheetAt(0).OleObjects.Single().Anchor.Should().Be(originalAnchor);
        CountPackages(adapter, workbook).Should().Be(1);
    }

    [Fact]
    public void LegacyAnchor_UpdateWithinCells_SynchronizesVmlAndRejectsSubpixelChange()
    {
        XNamespace sheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace drawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace packageNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace vmlNs = "urn:schemas-microsoft-com:vml";
        XNamespace excelNs = "urn:schemas-microsoft-com:office:excel";
        XElement Marker(string name, uint column, uint row) => new(sheetNs + name,
            new XElement(drawingNs + "col", column), new XElement(drawingNs + "colOff", 0),
            new XElement(drawingNs + "row", row), new XElement(drawingNs + "rowOff", 0));
        var root = new XElement(sheetNs + "worksheet",
            new XElement(sheetNs + "legacyDrawing", new XAttribute(relNs + "id", "rId1")),
            new XElement(sheetNs + "oleObjects", new XElement(sheetNs + "oleObject", new XAttribute("shapeId", 1025),
                new XElement(sheetNs + "objectPr", new XElement(sheetNs + "anchor", Marker("from", 1, 2), Marker("to", 3, 4))))));
        var rels = new XDocument(new XElement(packageNs + "Relationships",
            new XElement(packageNs + "Relationship", new XAttribute("Id", "rId1"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/vmlDrawing"),
                new XAttribute("Target", "../drawings/vmlDrawing1.vml"))));
        using var stream = new MemoryStream();
        using (var created = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            WriteText(created, "xl/drawings/vmlDrawing1.vml",
                "<xml xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:x=\"urn:schemas-microsoft-com:office:excel\"><v:shape id=\"_x0000_s1025\" style=\"position:absolute;margin-left:10pt;margin-top:20pt;width:40pt;height:30pt\"><x:ClientData><x:Anchor>1, 0, 2, 0, 3, 0, 4, 0</x:Anchor></x:ClientData></v:shape></xml>");
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Update);
        var item = new OleObjectModel
        {
            ShapeId = 1025,
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(1, 9525, 2, 19050), new DrawingAnchorPoint(3, 28575, 4, 38100)),
        };
        var sheet = new Workbook("LegacyAnchorTest").AddSheet("Data");
        XlsxWorksheetOleObjectAnchorWriter.Save(archive, "xl/worksheets/sheet1.xml", root, rels, item, sheet);
        var vml = XlsxPackageXmlEditor.LoadXml(archive.GetEntry("xl/drawings/vmlDrawing1.vml")!);
        var shape = vml.Descendants(vmlNs + "shape").Single();
        shape.Element(excelNs + "ClientData")!.Element(excelNs + "Anchor")!.Value.Should().Be("1, 1, 2, 2, 3, 3, 4, 4");
        ((string?)shape.Attribute("style")).Should().Contain("margin-left:10.75pt").And.Contain("width:41.5pt");
        XlsxFormControlMapper.ReadAnchorOffsets(root.Descendants(sheetNs + "anchor").Single()).Should().Be(item.Anchor);
        item.Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(2, 1, 2, 0), new DrawingAnchorPoint(4, 0, 4, 0));
        Action unsupported = () => XlsxWorksheetOleObjectAnchorWriter.Save(archive, "xl/worksheets/sheet1.xml", root, rels, item, sheet);
        unsupported.Should().Throw<InvalidDataException>();
    }

    private static void WriteText(ZipArchive archive, string path, string value)
    {
        using var writer = new StreamWriter(archive.CreateEntry(path).Open());
        writer.Write(value);
    }

    private static MemoryStream CreatePackageWorkbook(XlsxFileAdapter adapter)
    {
        var workbook = new Workbook("OleUndoTest");
        var sheet = workbook.AddSheet("Data");
        sheet.OleObjects.Add(new OleObjectModel
        {
            ProgId = "Package",
            FileName = "sample.dat",
            EmbeddedPackageBytes = OlePackagePayloadBuilder.Create("sample.dat", "sample.dat", [1, 2, 3]),
            PreviewImageBytes = PreviewPng,
            PreviewContentType = "image/png",
            DisplayAsIcon = true,
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(0, 0, 0, 0), new DrawingAnchorPoint(2, 0, 3, 0)),
        });
        var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        return stream;
    }

    private static byte[] ReadRelatedPayload(ZipArchive archive)
    {
        XNamespace sheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace packageNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        var worksheet = XlsxPackageXmlEditor.LoadXml(archive.GetEntry("xl/worksheets/sheet1.xml")!);
        var id = (string)worksheet.Descendants(sheetNs + "oleObject").Single().Attribute(relNs + "id")!;
        var rels = XlsxPackageXmlEditor.LoadXml(archive.GetEntry("xl/worksheets/_rels/sheet1.xml.rels")!);
        var target = (string)rels.Root!.Elements(packageNs + "Relationship").Single(rel => (string?)rel.Attribute("Id") == id).Attribute("Target")!;
        using var part = archive.GetEntry(XlsxPackagePath.ResolveRelationshipTarget("xl/worksheets/sheet1.xml", target))!.Open();
        using var buffer = new MemoryStream();
        part.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static int CountPackages(XlsxFileAdapter adapter, Workbook workbook)
    {
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var worksheet = XlsxPackageXmlEditor.LoadXml(archive.GetEntry("xl/worksheets/sheet1.xml")!);
        var ns = worksheet.Root!.Name.Namespace;
        return worksheet.Root.Element(ns + "oleObjects")?.Elements(ns + "oleObject").Count() ?? 0;
    }
}
