using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Resolves the drawing representations associated with an OLE shape ID.</summary>
internal sealed class XlsxOleObjectVisibility
{
    private static readonly XNamespace SheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace CompatNs = "http://schemas.microsoft.com/office/drawing/2010/main";
    private static readonly XNamespace VmlNs = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace OfficeNs = "urn:schemas-microsoft-com:office:office";
    private readonly string? _drawingPath;
    private readonly XDocument? _drawing;
    private readonly string? _vmlPath;
    private readonly XDocument? _vml;
    private readonly bool _resolved;

    private XlsxOleObjectVisibility(string? drawingPath, XDocument? drawing, string? vmlPath, XDocument? vml, bool resolved)
    {
        _drawingPath = drawingPath;
        _drawing = drawing;
        _vmlPath = vmlPath;
        _vml = vml;
        _resolved = resolved;
    }

    public static XlsxOleObjectVisibility Load(
        ZipArchive archive, XElement worksheetRoot, Func<string, string?> resolveRelationship)
    {
        var resolved = true;
        var (drawingPath, drawing) = LoadPart("drawing");
        var (vmlPath, vml) = LoadPart("legacyDrawing");
        return new(drawingPath, drawing, vmlPath, vml, resolved);

        (string?, XDocument?) LoadPart(string markerName)
        {
            var marker = worksheetRoot.Element(SheetNs + markerName);
            if (marker is null)
                return (null, null);
            var id = (string?)marker.Attribute(RelNs + "id");
            var path = id is null ? null : resolveRelationship(id);
            if (path is null || archive.GetEntry(path) is not { } entry)
            {
                resolved = false;
                return (null, null);
            }
            try { return (path, XlsxPackageXmlEditor.LoadXml(entry)); }
            catch (Exception ex) when (ex is System.Xml.XmlException or IOException)
            {
                resolved = false;
                return (null, null);
            }
        }
    }

    internal sealed record Target(
        bool IsVisible, bool CanSet, XElement? DrawingProperties, XElement? VmlShape, string? VmlStyle);

    public Target Find(uint? shapeId)
    {
        if (shapeId is null)
            return new(true, false, null, null, null);
        var id = shapeId.Value.ToString(CultureInfo.InvariantCulture);
        var spid = "_x0000_s" + id;
        var drawingMatches = _drawing?.Descendants(DrawingNs + "cNvPr")
            .Where(properties => (string?)properties.Attribute("id") == id ||
                properties.Descendants(CompatNs + "compatExt").Any(ext => (string?)ext.Attribute("spid") == spid))
            .ToArray() ?? [];
        var vmlMatches = _vml?.Descendants(VmlNs + "shape")
            .Where(shape => (string?)shape.Attribute("id") == spid || (string?)shape.Attribute(OfficeNs + "spid") == spid)
            .ToArray() ?? [];
        var canSet = _resolved && drawingMatches.Length <= 1 && vmlMatches.Length <= 1 &&
                     drawingMatches.Length + vmlMatches.Length > 0;
        var visible = true;
        foreach (var properties in drawingMatches)
        {
            var compatIds = properties.Descendants(CompatNs + "compatExt").Attributes("spid").Select(attr => attr.Value).ToArray();
            // A drawing's numeric cNvPr id is scoped to the drawing, not the
            // worksheet's legacy OLE shape IDs. A bare numeric match can be an
            // unrelated picture or shape.
            if (!compatIds.Contains(spid, StringComparer.Ordinal) || compatIds.Any(value => value != spid) ||
                properties.Ancestors(DrawingNs + "grpSp").Any() ||
                properties.Parent?.Name != DrawingNs + "nvSpPr" && properties.Parent?.Name != DrawingNs + "nvPicPr")
                canSet = false;
            var hidden = (string?)properties.Attribute("hidden");
            if (hidden is "1" or "true")
                visible = false;
            else if (hidden is not null and not "0" and not "false")
                canSet = false;
        }
        string? vmlStyle = null;
        foreach (var shape in vmlMatches)
        {
            var inheritedHidden = shape.Ancestors().Any(parent => (string?)parent.Attribute("style") is { } parentStyle &&
                (!TryReadVmlVisibility(parentStyle, out var parentVisible) || !parentVisible));
            if ((string?)shape.Attribute(OfficeNs + "spid") is { } actualSpid && actualSpid != spid ||
                shape.Ancestors(VmlNs + "group").Any() ||
                inheritedHidden)
                canSet = false;
            if (inheritedHidden)
                visible = false;
            var style = (string?)shape.Attribute("style") ?? "";
            if (!TryReadVmlVisibility(style, out var vmlVisible))
            {
                canSet = false;
                visible &= vmlVisible;
            }
            else
            {
                // A hidden DrawingML wrapper and a visible VML shape can represent
                // different compatibility branches. Do not rewrite conflicting data.
                if (drawingMatches.Length > 0 && visible != vmlVisible)
                    canSet = false;
                visible &= vmlVisible;
            }
            vmlStyle = style;
        }
        return new(visible, canSet, drawingMatches.Length == 1 ? drawingMatches[0] : null,
            vmlMatches.Length == 1 ? vmlMatches[0] : null, vmlStyle);
    }

    public static void Save(
        ZipArchive archive, string worksheetPath, XElement worksheetRoot, XDocument worksheetRels, OleObjectModel item)
    {
        var sources = Load(archive, worksheetRoot, id =>
        {
            var rel = worksheetRels.Root?.Elements(PackageRelNs + "Relationship")
                .FirstOrDefault(element => (string?)element.Attribute("Id") == id);
            var target = (string?)rel?.Attribute("Target");
            return target is null || string.Equals((string?)rel?.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase)
                ? null : XlsxPackagePath.ResolveRelationshipTarget(worksheetPath, target);
        });
        var target = sources.Find(item.ShapeId);
        if (!target.CanSet)
            throw new InvalidDataException("This OLE object's visibility cannot safely be changed.");

        if (target.DrawingProperties is { } properties && sources._drawingPath is { } drawingPath && sources._drawing is { } drawing)
        {
            var markerId = (string)worksheetRoot.Element(SheetNs + "drawing")!.Attribute(RelNs + "id")!;
            var privatePath = EnsurePrivateDrawingPart(archive, worksheetPath, worksheetRels, markerId, drawingPath);
            properties.SetAttributeValue("hidden", item.IsVisible ? null : "1");
            XlsxPackageXmlEditor.ReplaceXml(archive, privatePath, drawing);
        }
        if (target.VmlShape is { } shape && sources._vmlPath is { } vmlPath && sources._vml is { } vml)
        {
            var markerId = (string)worksheetRoot.Element(SheetNs + "legacyDrawing")!.Attribute(RelNs + "id")!;
            var privatePath = XlsxWorksheetOleObjectWriter.EnsurePrivateVmlPart(
                archive, worksheetPath, worksheetRels, markerId, vmlPath);
            shape.SetAttributeValue("style", SetVmlVisibility(target.VmlStyle ?? "", item.IsVisible));
            XlsxPackageXmlEditor.ReplaceXml(archive, privatePath, vml);
        }
    }

    private static bool TryReadVmlVisibility(string style, out bool visible)
    {
        visible = true;
        var found = false;
        foreach (var declaration in style.Split(';'))
        {
            var colon = declaration.IndexOf(':');
            if (colon < 0)
                continue;
            var name = declaration[..colon].Trim();
            var value = declaration[(colon + 1)..].Trim();
            if (name.Equals("display", StringComparison.OrdinalIgnoreCase) && value.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                visible = false;
                return false;
            }
            if (!name.Equals("visibility", StringComparison.OrdinalIgnoreCase))
                continue;
            if (found)
                return false;
            found = true;
            if (value.Equals("hidden", StringComparison.OrdinalIgnoreCase))
                visible = false;
            else if (!value.Equals("visible", StringComparison.OrdinalIgnoreCase) && !value.Equals("inherit", StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private static string SetVmlVisibility(string style, bool visible)
    {
        var parts = style.Split(';');
        for (var index = 0; index < parts.Length; index++)
        {
            var colon = parts[index].IndexOf(':');
            if (colon >= 0 && parts[index][..colon].Trim().Equals("visibility", StringComparison.OrdinalIgnoreCase))
            {
                parts[index] = parts[index][..(colon + 1)] + (visible ? "inherit" : "hidden");
                return string.Join(';', parts);
            }
        }
        return visible ? style : style.TrimEnd(';') + (style.Length == 0 ? "" : ";") + "visibility:hidden";
    }

    private static string EnsurePrivateDrawingPart(
        ZipArchive archive, string worksheetPath, XDocument worksheetRels, string markerId, string drawingPath)
    {
        if (!XlsxWorksheetOleObjectWriter.HasOtherRelationshipToPart(archive, worksheetPath, worksheetRels, drawingPath, markerId))
            return drawingPath;
        var directory = drawingPath[..(drawingPath.LastIndexOf('/') + 1)];
        var index = 1;
        string copyPath;
        do { copyPath = directory + "freexOleDrawing" + index++ + ".xml"; }
        while (archive.GetEntry(copyPath) is not null);
        XlsxWorksheetOleObjectWriter.CopyPart(archive, drawingPath, copyPath);
        var sourceRels = XlsxPackagePath.GetRelationshipPartPath(drawingPath);
        if (archive.GetEntry(sourceRels) is not null)
            XlsxWorksheetOleObjectWriter.CopyPart(archive, sourceRels, XlsxPackagePath.GetRelationshipPartPath(copyPath));
        worksheetRels.Root!.Elements(PackageRelNs + "Relationship")
            .Single(element => (string?)element.Attribute("Id") == markerId)
            .SetAttributeValue("Target", XlsxPackagePath.GetRelationshipTarget(worksheetPath, copyPath));
        XlsxPackageXmlEditor.EnsureSpecificContentType(
            archive, "/" + copyPath, "application/vnd.openxmlformats-officedocument.drawing+xml");
        return copyPath;
    }
}
