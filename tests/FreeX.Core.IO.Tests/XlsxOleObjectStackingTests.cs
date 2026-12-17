using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxOleObjectStackingTests
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Compat = "http://schemas.microsoft.com/office/drawing/2010/main";
    private const string DrawingPath = "xl/drawings/drawing1.xml";

    [Fact]
    public void SaveAndReload_MixedShapeAndOle_ReordersOnlyTheSelectedSheet()
    {
        using var source = CreateMixedWorkbook();
        var adapter = new XlsxFileAdapter();
        var workbook = adapter.Load(source);
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Should().ContainSingle().Subject;
        var ole = sheet.OleObjects.Should().ContainSingle().Subject;
        ole.CanReorder.Should().BeTrue();
        DrawingObjectZOrder.GetNormalizedOrder(sheet).Select(e => e.Kind)
            .Should().Equal(SelectionPaneObjectKind.Shape, SelectionPaneObjectKind.OleObject);
        sheet.DrawingObjectZOrder.Clear();
        sheet.DrawingObjectZOrder.Add(new(SelectionPaneObjectKind.OleObject, ole.Id));
        sheet.DrawingObjectZOrder.Add(new(SelectionPaneObjectKind.Shape, shape.Id));

        using var saved = new MemoryStream();
        adapter.Save(workbook, saved);
        saved.Position = 0;
        var reloaded = adapter.Load(saved);
        DrawingObjectZOrder.GetNormalizedOrder(reloaded.GetSheetAt(0)).Select(e => e.Kind)
            .Should().Equal(SelectionPaneObjectKind.OleObject, SelectionPaneObjectKind.Shape);
        DrawingObjectZOrder.GetNormalizedOrder(reloaded.GetSheetAt(1)).Select(e => e.Kind)
            .Should().Equal(SelectionPaneObjectKind.Shape, SelectionPaneObjectKind.OleObject);
        reloaded.GetSheetAt(0).DrawingShapes.Should().ContainSingle();
        reloaded.GetSheetAt(0).OleObjects.Should().ContainSingle();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Load_UnsupportedOrAmbiguousAnchor_DisablesOleReordering(bool addChart)
    {
        using var source = CreateMixedWorkbook(addChart ? "chart" : "duplicate");
        var workbook = new XlsxFileAdapter().Load(source);
        workbook.GetSheetAt(0).OleObjects.Should().ContainSingle().Subject.CanReorder.Should().BeFalse();
    }

    private static MemoryStream CreateMixedWorkbook(string? unsupported = null)
    {
        var source = XlsxOleObjectVisibilityTests.CreateWorkbook();
        using (var archive = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var drawing = XlsxPackageXmlEditor.LoadXml(archive.GetEntry(DrawingPath)!);
            var oleAnchor = drawing.Root!.Element(Xdr + "twoCellAnchor")!;
            var ordinary = new XElement(oleAnchor);
            var props = ordinary.Descendants(Xdr + "cNvPr").Single();
            props.SetAttributeValue("id", "42");
            props.SetAttributeValue("name", "Rectangle");
            props.Descendants(Compat + "compatExt").Remove();
            ordinary.Descendants(Xdr + "spPr").Single().Add(
                new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")));
            oleAnchor.AddBeforeSelf(ordinary);
            if (unsupported == "duplicate")
                ordinary.AddAfterSelf(new XElement(ordinary));
            else if (unsupported == "chart")
                oleAnchor.AddAfterSelf(new XElement(Xdr + "twoCellAnchor", new XElement(Xdr + "graphicFrame")));
            XlsxPackageXmlEditor.ReplaceXml(archive, DrawingPath, drawing);
        }
        source.Position = 0;
        return source;
    }
}
