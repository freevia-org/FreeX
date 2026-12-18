using System.IO.Compression;
using System.Globalization;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Preserves the DrawingML compatibility anchor belonging to a worksheet OLE object.</summary>
internal static class XlsxOleDrawingAnchor
{
    private static readonly XNamespace SheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace CompatNs = "http://schemas.microsoft.com/office/drawing/2010/main";
    private static readonly XNamespace ContentNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string DrawingType = "application/vnd.openxmlformats-officedocument.drawing+xml";
    private const long MaxResourceBytes = 128L * 1024 * 1024;
    private const int MaxAnchorCharacters = 4 * 1024 * 1024;

    public static OleDrawingAnchorCapsule? Capture(
        ZipArchive archive, string worksheetPath, XElement worksheetRoot, XDocument worksheetRels, uint shapeId)
    {
        var (path, drawing) = ReadDrawing(archive, worksheetPath, worksheetRoot, worksheetRels);
        if (drawing is null || path is null || FindAnchor(drawing, shapeId) is not { } anchor)
            return null;

        var xml = CopyWithNamespaces(anchor).ToString(SaveOptions.DisableFormatting);
        if (xml.Length > MaxAnchorCharacters)
            throw new InvalidDataException("The OLE drawing anchor exceeds the restoration size limit.");
        var ids = anchor.DescendantsAndSelf().Attributes().Where(a => a.Name.Namespace == RelNs)
            .Select(a => a.Value).Distinct(StringComparer.Ordinal).ToArray();
        var rels = ReadRels(archive, path);
        var resources = new List<OleDrawingAnchorRelationship>();
        long totalBytes = 0;
        foreach (var id in ids)
        {
            var matches = rels.Root!.Elements(PackageNs + "Relationship")
                .Where(r => (string?)r.Attribute("Id") == id).ToArray();
            if (matches.Length != 1 || (string?)matches[0].Attribute("Type") is not { } type ||
                (string?)matches[0].Attribute("Target") is not { } target)
                throw new InvalidDataException("The OLE drawing anchor has a missing or ambiguous relationship.");
            var mode = (string?)matches[0].Attribute("TargetMode");
            string? part = null;
            byte[]? bytes = null;
            string? contentType = null;
            if (!string.Equals(mode, "External", StringComparison.OrdinalIgnoreCase))
            {
                // Other internal relationships may have their own dependent parts.
                if (type != RelNs.NamespaceName + "/image")
                    throw new InvalidDataException("The OLE drawing anchor has an unsupported internal relationship.");
                part = XlsxPackagePath.ResolveRelationshipTarget(path, target);
                bytes = ReadBytes(archive, part, MaxResourceBytes - totalBytes);
                contentType = ReadContentType(archive, part);
                if (bytes is null || contentType is null)
                    throw new InvalidDataException("The OLE drawing resource is missing or exceeds the restoration size limit.");
                totalBytes += bytes.Length;
            }
            resources.Add(new(id, type, target, mode, part, bytes, contentType));
        }
        return new(path, xml, resources);
    }

    public static void Remove(
        ZipArchive archive, string worksheetPath, XElement worksheetRoot, XDocument worksheetRels, uint shapeId)
    {
        var (path, drawing) = ReadDrawing(archive, worksheetPath, worksheetRoot, worksheetRels);
        if (path is null || drawing is null || FindAnchor(drawing, shapeId) is not { } anchor)
            return;
        var ids = anchor.DescendantsAndSelf().Attributes().Where(a => a.Name.Namespace == RelNs)
            .Select(a => a.Value).ToHashSet(StringComparer.Ordinal);
        var privatePath = EnsurePrivateDrawing(archive, worksheetPath, worksheetRoot, worksheetRels, path);
        anchor.Remove();
        var rels = ReadRels(archive, privatePath);
        foreach (var rel in rels.Root!.Elements(PackageNs + "Relationship").ToArray())
        {
            var id = (string?)rel.Attribute("Id");
            if (id is not null && ids.Contains(id) &&
                !drawing.Descendants().Attributes().Any(a => a.Name.Namespace == RelNs && a.Value == id))
                rel.Remove();
        }
        XlsxPackageXmlEditor.ReplaceXml(archive, privatePath, drawing);
        XlsxPackageXmlEditor.ReplaceXml(archive, XlsxPackagePath.GetRelationshipPartPath(privatePath), rels);
        // Resource parts are immutable here: other drawings or package relationships may share them.
    }

    /// <summary>Updates the two-cell compatibility anchor, if one exists for this OLE object.</summary>
    public static bool UpdateGeometry(
        ZipArchive archive, string worksheetPath, XElement worksheetRoot, XDocument worksheetRels,
        uint shapeId, DrawingAnchorRange geometry)
    {
        var (path, drawing) = ReadDrawing(archive, worksheetPath, worksheetRoot, worksheetRels);
        if (path is null || drawing is null || FindAnchor(drawing, shapeId) is not { } anchor)
            return false;
        if (anchor.Name != DrawingNs + "twoCellAnchor")
            throw new InvalidDataException("This OLE drawing does not support a two-cell anchor update.");

        var from = RequireMarker("from");
        var to = RequireMarker("to");
        var privatePath = EnsurePrivateDrawing(archive, worksheetPath, worksheetRoot, worksheetRels, path);
        SetMarker(from, geometry.From);
        SetMarker(to, geometry.To);
        XlsxPackageXmlEditor.ReplaceXml(archive, privatePath, drawing);
        return true;

        XElement RequireMarker(string name)
        {
            var markers = anchor.Elements(DrawingNs + name).ToArray();
            if (markers.Length != 1 || new[] { "col", "colOff", "row", "rowOff" }
                    .Any(field => markers[0].Elements(DrawingNs + field).Count() != 1))
                throw new InvalidDataException("The OLE drawing has an unsupported two-cell marker.");
            return markers[0];
        }

        static void SetMarker(XElement marker, DrawingAnchorPoint point)
        {
            marker.Element(DrawingNs + "col")!.Value = point.Column.ToString(CultureInfo.InvariantCulture);
            marker.Element(DrawingNs + "colOff")!.Value = point.ColumnOffsetEmu.ToString(CultureInfo.InvariantCulture);
            marker.Element(DrawingNs + "row")!.Value = point.Row.ToString(CultureInfo.InvariantCulture);
            marker.Element(DrawingNs + "rowOff")!.Value = point.RowOffsetEmu.ToString(CultureInfo.InvariantCulture);
        }
    }

    public static void Restore(
        ZipArchive archive, string worksheetPath, XElement worksheetRoot, XDocument worksheetRels,
        uint shapeId, OleDrawingAnchorCapsule capsule)
    {
        var (path, drawing) = ReadDrawing(archive, worksheetPath, worksheetRoot, worksheetRels);
        if (drawing is null || path is null)
        {
            path = AllocatePart(archive, capsule.DrawingPartPath, "freexRestoredOleDrawing", ".xml");
            drawing = new XDocument(new XElement(DrawingNs + "wsDr", new XAttribute(XNamespace.Xmlns + "xdr", DrawingNs.NamespaceName)));
            var id = XlsxPackageXmlEditor.NextRelationshipId(worksheetRels, PackageNs);
            worksheetRels.Root!.Add(new XElement(PackageNs + "Relationship", new XAttribute("Id", id),
                new XAttribute("Type", RelNs.NamespaceName + "/drawing"),
                new XAttribute("Target", XlsxPackagePath.GetRelationshipTarget(worksheetPath, path))));
            var marker = new XElement(SheetNs + "drawing", new XAttribute(RelNs + "id", id));
            XlsxWorksheetElementOrder.Insert(worksheetRoot, marker);
            XlsxPackageXmlEditor.EnsureSpecificContentType(archive, "/" + path, DrawingType);
        }
        else
        {
            if (FindAnchor(drawing, shapeId) is not null)
                throw new InvalidDataException("An OLE drawing anchor with this shape ID already exists.");
            path = EnsurePrivateDrawing(archive, worksheetPath, worksheetRoot, worksheetRels, path);
        }

        if (capsule.AnchorXml.Length > MaxAnchorCharacters)
            throw new InvalidDataException("The OLE drawing anchor exceeds the restoration size limit.");
        using var xmlStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(capsule.AnchorXml), writable: false);
        var anchor = XlsxPackageXmlEditor.LoadXml(xmlStream).Root ??
            throw new InvalidDataException("The OLE drawing anchor is empty.");
        var properties = anchor.Descendants(DrawingNs + "cNvPr").SingleOrDefault() ??
            throw new InvalidDataException("The OLE drawing anchor has no nonvisual properties.");
        var drawingIds = drawing.Descendants(DrawingNs + "cNvPr").Attributes("id")
            .Select(a => a.Value).ToHashSet(StringComparer.Ordinal);
        if ((string?)properties.Attribute("id") is not { } drawingId || drawingIds.Contains(drawingId))
        {
            uint nextId = 1;
            while (drawingIds.Contains(nextId.ToString(CultureInfo.InvariantCulture)))
            {
                if (nextId == uint.MaxValue)
                    throw new InvalidDataException("No drawing property ID is available for the restored OLE object.");
                nextId++;
            }
            properties.SetAttributeValue("id", nextId.ToString(CultureInfo.InvariantCulture));
        }
        var rels = ReadRels(archive, path);
        foreach (var resource in capsule.Relationships)
        {
            var target = resource.Target;
            if (resource.PartPath is { } originalPath)
            {
                var bytes = resource.PartBytes ??
                    throw new InvalidDataException("The OLE drawing resource is unavailable.");
                var existing = ReadBytes(archive, originalPath, MaxResourceBytes);
                var restoredPath = existing is not null && existing.AsSpan().SequenceEqual(bytes)
                    ? originalPath : AllocatePart(archive, originalPath, "freexRestoredOleImage", Path.GetExtension(originalPath));
                if (archive.GetEntry(restoredPath) is null)
                {
                    using var output = archive.CreateEntry(restoredPath).Open();
                    output.Write(bytes);
                    if (resource.ContentType is { } contentType)
                        XlsxPackageXmlEditor.EnsureSpecificContentType(archive, "/" + restoredPath, contentType);
                }
                target = XlsxPackagePath.GetRelationshipTarget(path, restoredPath);
            }
            var newId = XlsxPackageXmlEditor.NextRelationshipId(rels, PackageNs);
            rels.Root!.Add(new XElement(PackageNs + "Relationship", new XAttribute("Id", newId),
                new XAttribute("Type", resource.Type), new XAttribute("Target", target),
                resource.TargetMode is null ? null : new XAttribute("TargetMode", resource.TargetMode)));
            foreach (var attr in anchor.DescendantsAndSelf().Attributes().Where(a => a.Name.Namespace == RelNs && a.Value == resource.Id))
                attr.Value = newId;
        }
        drawing.Root!.Add(anchor);
        XlsxPackageXmlEditor.ReplaceXml(archive, path, drawing);
        if (capsule.Relationships.Count > 0)
            XlsxPackageXmlEditor.ReplaceXml(archive, XlsxPackagePath.GetRelationshipPartPath(path), rels);
    }

    internal static (string? Path, XDocument? Drawing) ReadDrawing(
        ZipArchive archive, string worksheetPath, XElement root, XDocument rels)
    {
        var marker = root.Element(SheetNs + "drawing");
        if (marker is null)
            return (null, null);
        var id = (string?)marker.Attribute(RelNs + "id");
        var matches = rels.Root?.Elements(PackageNs + "Relationship").Where(r => (string?)r.Attribute("Id") == id).ToArray();
        if (id is null || matches is not { Length: 1 } ||
            (string?)matches[0].Attribute("Target") is not { } target ||
            string.Equals((string?)matches[0].Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The worksheet drawing relationship is missing or ambiguous.");
        var path = XlsxPackagePath.ResolveRelationshipTarget(worksheetPath, target);
        var entry = archive.GetEntry(path) ?? throw new InvalidDataException("The worksheet drawing is missing.");
        var drawing = XlsxPackageXmlEditor.LoadXml(entry);
        if (drawing.Root?.Name != DrawingNs + "wsDr")
            throw new InvalidDataException("The worksheet drawing is unsupported.");
        return (path, drawing);
    }

    internal static XElement? FindAnchor(XDocument drawing, uint shapeId)
    {
        var spid = "_x0000_s" + shapeId.ToString(CultureInfo.InvariantCulture);
        var matches = drawing.Descendants(CompatNs + "compatExt").Where(e => (string?)e.Attribute("spid") == spid).ToArray();
        if (matches.Length == 0)
            return null;
        if (matches.Length != 1 || matches[0].Ancestors(DrawingNs + "grpSp").Any())
            throw new InvalidDataException("The OLE drawing anchor is grouped or ambiguous.");
        var properties = matches[0].Ancestors(DrawingNs + "cNvPr").SingleOrDefault();
        var anchor = matches[0].Ancestors().FirstOrDefault(e => e.Parent == drawing.Root);
        if (properties is null || anchor is null ||
            anchor.Name != DrawingNs + "twoCellAnchor" && anchor.Name != DrawingNs + "oneCellAnchor" &&
            anchor.Name != DrawingNs + "absoluteAnchor" ||
            anchor.Descendants(DrawingNs + "cNvPr").Count() != 1)
            throw new InvalidDataException("The OLE drawing anchor has an unsupported structure.");
        return anchor;
    }

    internal static string EnsurePrivateDrawing(
        ZipArchive archive, string worksheetPath, XElement root, XDocument rels, string path)
    {
        var id = (string?)root.Element(SheetNs + "drawing")?.Attribute(RelNs + "id") ??
            throw new InvalidDataException("The worksheet drawing marker is missing.");
        if (!XlsxWorksheetOleObjectWriter.HasOtherRelationshipToPart(archive, worksheetPath, rels, path, id))
            return path;
        var copy = AllocatePart(archive, path, "freexOleDrawing", ".xml");
        XlsxWorksheetOleObjectWriter.CopyPart(archive, path, copy);
        var sourceRels = XlsxPackagePath.GetRelationshipPartPath(path);
        if (archive.GetEntry(sourceRels) is not null)
            XlsxWorksheetOleObjectWriter.CopyPart(archive, sourceRels, XlsxPackagePath.GetRelationshipPartPath(copy));
        rels.Root!.Elements(PackageNs + "Relationship").Single(r => (string?)r.Attribute("Id") == id)
            .SetAttributeValue("Target", XlsxPackagePath.GetRelationshipTarget(worksheetPath, copy));
        XlsxPackageXmlEditor.EnsureSpecificContentType(archive, "/" + copy, DrawingType);
        return copy;
    }

    private static XDocument ReadRels(ZipArchive archive, string path) =>
        archive.GetEntry(XlsxPackagePath.GetRelationshipPartPath(path)) is { } entry
            ? XlsxPackageXmlEditor.LoadXml(entry) : new XDocument(new XElement(PackageNs + "Relationships"));

    private static XElement CopyWithNamespaces(XElement source)
    {
        var copy = new XElement(source);
        foreach (var attr in source.Ancestors().Attributes().Where(a => a.IsNamespaceDeclaration))
            if (copy.Attribute(attr.Name) is null)
                copy.Add(new XAttribute(attr));
        return copy;
    }

    private static string AllocatePart(ZipArchive archive, string preferred, string prefix, string extension)
    {
        if (archive.GetEntry(preferred) is null)
            return preferred;
        var directory = preferred[..(preferred.LastIndexOf('/') + 1)];
        var index = 1;
        string path;
        do { path = directory + prefix + index++ + extension; }
        while (archive.GetEntry(path) is not null);
        return path;
    }

    private static byte[]? ReadBytes(ZipArchive archive, string path, long limit)
    {
        if (limit < 0 || archive.GetEntry(path) is not { } entry)
            return null;
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int count;
        while ((count = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + count > limit)
                return null;
            buffer.Write(chunk, 0, count);
        }
        return buffer.ToArray();
    }

    private static string? ReadContentType(ZipArchive archive, string path)
    {
        if (archive.GetEntry("[Content_Types].xml") is not { } entry)
            return null;
        var root = XlsxPackageXmlEditor.LoadXml(entry).Root;
        return (string?)root?.Elements(ContentNs + "Override").FirstOrDefault(e =>
                   string.Equals((string?)e.Attribute("PartName"), "/" + path, StringComparison.OrdinalIgnoreCase))?.Attribute("ContentType") ??
               (string?)root?.Elements(ContentNs + "Default").FirstOrDefault(e =>
                   string.Equals((string?)e.Attribute("Extension"), Path.GetExtension(path).TrimStart('.'), StringComparison.OrdinalIgnoreCase))?.Attribute("ContentType");
    }
}
