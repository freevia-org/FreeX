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

    [Fact]
    public void Save_AuthorsPackagePayloadAndAnchoredPreviewThatReloads()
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
            DisplayAsIcon = true,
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
        loadedOle.DisplayAsIcon.Should().BeTrue();
        loadedOle.Anchor!.To.Row.Should().Be(3);
        loadedOle.PreviewImageBytes.Should().Equal(PreviewPng);
        loadedOle.FileName.Should().Be("sample.dat");
        loadedOle.IsSourceLoaded.Should().BeTrue();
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
