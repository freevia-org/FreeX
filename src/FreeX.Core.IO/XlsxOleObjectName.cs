using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Reads and edits the Selection Pane name on a verified OLE drawing wrapper.</summary>
internal sealed class XlsxOleObjectName
{
    private static readonly XNamespace SheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private readonly XDocument? _drawing;

    private XlsxOleObjectName(XDocument? drawing) => _drawing = drawing;

    public static XlsxOleObjectName Load(
        ZipArchive archive, XElement worksheetRoot, Func<string, string?> resolveRelationship)
    {
        var id = (string?)worksheetRoot.Element(SheetNs + "drawing")?.Attribute(RelNs + "id");
        var path = id is null ? null : resolveRelationship(id);
        if (path is null || archive.GetEntry(path) is not { } entry)
            return new(null);
        try
        {
            var drawing = XlsxPackageXmlEditor.LoadXml(entry);
            return new(drawing.Root?.Name == DrawingNs + "wsDr" ? drawing : null);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException)
        {
            return new(null);
        }
    }

    public (string? Name, bool CanRename) Find(uint? shapeId)
    {
        if (_drawing is null || shapeId is null)
            return (null, false);
        try
        {
            var properties = FindProperties(_drawing, shapeId.Value);
            var name = (string?)properties?.Attribute("name");
            return (name, name is not null);
        }
        catch (InvalidDataException)
        {
            return (null, false);
        }
    }

    public static void Save(
        ZipArchive archive, string worksheetPath, XElement worksheetRoot, XDocument worksheetRels, OleObjectModel item)
    {
        if (item.ShapeId is not { } shapeId || string.IsNullOrWhiteSpace(item.ShapeName))
            throw new InvalidDataException("The OLE object has no supported drawing name.");
        var (path, drawing) = XlsxOleDrawingAnchor.ReadDrawing(archive, worksheetPath, worksheetRoot, worksheetRels);
        if (path is null || drawing is null || FindProperties(drawing, shapeId) is not { } properties ||
            properties.Attribute("name") is null)
            throw new InvalidDataException("This OLE object's drawing name cannot safely be changed.");
        var privatePath = XlsxOleDrawingAnchor.EnsurePrivateDrawing(archive, worksheetPath, worksheetRoot, worksheetRels, path);
        properties.SetAttributeValue("name", item.ShapeName);
        XlsxPackageXmlEditor.ReplaceXml(archive, privatePath, drawing);
    }

    private static XElement? FindProperties(XDocument drawing, uint shapeId)
    {
        var anchor = XlsxOleDrawingAnchor.FindAnchor(drawing, shapeId);
        if (anchor is null)
            return null;
        var properties = anchor.Descendants(DrawingNs + "cNvPr").Single();
        var parent = properties.Parent;
        if (parent?.Name == DrawingNs + "nvSpPr" && parent.Parent?.Name == DrawingNs + "sp" ||
            parent?.Name == DrawingNs + "nvPicPr" && parent.Parent?.Name == DrawingNs + "pic")
            return properties;
        throw new InvalidDataException("The OLE drawing name has an unsupported structure.");
    }
}
