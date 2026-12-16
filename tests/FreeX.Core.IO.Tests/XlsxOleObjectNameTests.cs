using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using FluentAssertions;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxOleObjectNameTests
{
    [Fact]
    public void SaveAndReload_RenameImportedObject_LeavesSharedDrawingAndPayloadAlone()
    {
        using var source = XlsxOleObjectVisibilityTests.CreateWorkbook();
        var adapter = new XlsxFileAdapter();
        var workbook = adapter.Load(source);
        var item = workbook.GetSheetAt(0).OleObjects.Should().ContainSingle().Subject;
        item.ShapeName.Should().Be("Object 1");
        item.CanRename.Should().BeTrue();
        var fileName = item.FileName;
        item.ShapeName = "Renamed object";
        item.IsNameDirty = true;

        using var renamed = new MemoryStream();
        adapter.Save(workbook, renamed);
        item.IsNameDirty.Should().BeFalse();
        renamed.Position = 0;
        var reloaded = adapter.Load(renamed);
        var renamedItem = reloaded.GetSheetAt(0).OleObjects.Should().ContainSingle().Subject;
        renamedItem.ShapeName.Should().Be("Renamed object");
        renamedItem.FileName.Should().Be(fileName);
        reloaded.GetSheetAt(1).OleObjects.Should().ContainSingle().Subject.ShapeName.Should().Be("Object 1");

        renamedItem.ShapeName = "Object 1";
        renamedItem.IsNameDirty = true;
        using var undone = new MemoryStream();
        adapter.Save(reloaded, undone);
        undone.Position = 0;
        adapter.Load(undone).GetSheetAt(0).OleObjects.Should().ContainSingle().Subject.ShapeName.Should().Be("Object 1");
        undone.Position = 0;
        using var archive = new ZipArchive(undone, ZipArchiveMode.Read, leaveOpen: true);
        using var payload = archive.GetEntry("xl/embeddings/oleObject1.bin")!.Open();
        using var bytes = new MemoryStream();
        payload.CopyTo(bytes);
        bytes.ToArray().Should().Equal(Encoding.ASCII.GetBytes("payload"));
    }

    [Fact]
    public void Read_WithoutVerifiedCompatibilityIdentity_DoesNotAllowRename()
    {
        using var source = XlsxOleObjectVisibilityTests.CreateWorkbook();
        using var archive = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true);
        const string drawingPath = "xl/drawings/drawing1.xml";
        using var entry = archive.GetEntry(drawingPath)!.Open();
        var drawing = XlsxPackageXmlEditor.LoadXml(entry);
        entry.Dispose();
        System.Xml.Linq.XNamespace compat = "http://schemas.microsoft.com/office/drawing/2010/main";
        drawing.Descendants(compat + "compatExt").Remove();
        XlsxPackageXmlEditor.ReplaceXml(archive, drawingPath, drawing);
        System.Xml.Linq.XNamespace sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        System.Xml.Linq.XNamespace rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var root = new System.Xml.Linq.XElement(sheet + "worksheet",
            new System.Xml.Linq.XElement(sheet + "drawing", new System.Xml.Linq.XAttribute(rel + "id", "rIdDrawing")));
        var names = XlsxOleObjectName.Load(archive, root, _ => drawingPath);
        names.Find(1025).CanRename.Should().BeFalse();
    }
}
