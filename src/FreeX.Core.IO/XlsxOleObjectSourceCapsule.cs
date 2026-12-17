using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Retains the original object graph for an undo after its deletion was saved.</summary>
internal static class XlsxOleObjectSourceCapsule
{
    private static readonly XNamespace SheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace McNs = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly XNamespace VmlNs = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace ContentNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const long MaxPartBytes = 128L * 1024 * 1024;

    public static OleObjectSourceCapsule Capture(
        ZipArchive archive, string worksheetPath, XElement oleElement, OleObjectModel model)
    {
        // Preserve the compatibility branches when they describe this object alone.
        var wrapper = oleElement.Ancestors(McNs + "AlternateContent").FirstOrDefault();
        var source = wrapper is not null && wrapper.Descendants(SheetNs + "oleObject")
            .All(element => (string?)element.Attribute("shapeId") == (string?)oleElement.Attribute("shapeId"))
            ? wrapper : oleElement;
        var objectXml = CopyWithNamespaces(source);
        var rels = ReadRelationships(archive, worksheetPath);
        var ids = objectXml.DescendantsAndSelf().Attributes()
            .Where(attribute => attribute.Name.Namespace == RelNs)
            .Select(attribute => attribute.Value).ToHashSet(StringComparer.Ordinal);
        var objectRels = rels.Where(rel => ids.Contains(rel.Id)).ToArray();
        if (objectRels.Length != ids.Count)
            throw new InvalidDataException("The OLE object references a missing worksheet relationship.");
        var primary = rels.FirstOrDefault(rel => rel.Id == (string?)oleElement.Attribute(RelNs + "id"));
        var payloadPath = InternalPath(worksheetPath, primary);
        var payload = ReadPart(archive, payloadPath);
        if (payloadPath is not null && payload is null)
            throw new InvalidDataException("The OLE payload is missing or exceeds the restoration size limit.");
        var previewId = (string?)oleElement.Element(SheetNs + "objectPr")?.Attribute(RelNs + "id");
        var previewPath = InternalPath(worksheetPath, rels.FirstOrDefault(rel => rel.Id == previewId));
        var preview = model.PreviewImageBytes ?? ReadPart(archive, previewPath);
        if (previewPath is not null && preview is null)
            throw new InvalidDataException("The OLE preview is missing or exceeds the restoration size limit.");

        string? vmlPath = null;
        string? shapeXml = null;
        byte[]? vmlBytes = null;
        byte[]? vmlPreview = null;
        string? vmlPreviewType = null;
        OleObjectSourceRelationship[] vmlRels = [];
        OleDrawingAnchorCapsule? drawingAnchor = null;
        if (model.ShapeId is { } drawingShapeId)
        {
            var relsPath = XlsxPackagePath.GetRelationshipPartPath(worksheetPath);
            var worksheetRels = archive.GetEntry(relsPath) is { } relsEntry
                ? XlsxPackageXmlEditor.LoadXml(relsEntry)
                : new XDocument(new XElement(PackageRelNs + "Relationships"));
            drawingAnchor = XlsxOleDrawingAnchor.Capture(
                archive, worksheetPath, oleElement.Document!.Root!, worksheetRels, drawingShapeId);
        }
        var legacyId = (string?)oleElement.Document?.Root?.Element(SheetNs + "legacyDrawing")?.Attribute(RelNs + "id");
        var legacyPath = InternalPath(worksheetPath, rels.FirstOrDefault(rel => rel.Id == legacyId));
        if (model.ShapeId is { } shapeId && legacyPath is not null && archive.GetEntry(legacyPath) is not null)
        {
            try
            {
                var legacyBytes = ReadPart(archive, legacyPath) ??
                    throw new InvalidDataException("The OLE VML drawing exceeds the restoration size limit.");
                using var legacyStream = new MemoryStream(legacyBytes, writable: false);
                var vml = XlsxPackageXmlEditor.LoadXml(legacyStream);
                var shape = XlsxOleVmlIdentity.Find(vml, shapeId);
                if (shape is not null)
                {
                    if (shape.Ancestors(VmlNs + "group").Any())
                        throw new InvalidDataException("The grouped OLE VML shape cannot safely be restored.");
                    vmlPath = legacyPath;
                    shapeXml = CopyWithNamespaces(shape).ToString(SaveOptions.DisableFormatting);
                    vmlBytes = legacyBytes;
                    vmlRels = ReadRelationships(archive, legacyPath);
                    var imageIds = shape.DescendantsAndSelf().Attributes()
                        .Where(attribute => attribute.Name == RelNs + "id" ||
                            attribute.Name == XName.Get("relid", "urn:schemas-microsoft-com:office:office"))
                        .Select(attribute => attribute.Value).Distinct(StringComparer.Ordinal).ToArray();
                    if (imageIds.Any(id => !vmlRels.Any(rel => rel.Id == id)))
                        throw new InvalidDataException("The OLE VML shape references a missing relationship.");
                    var imagePaths = imageIds.Select(id => InternalPath(legacyPath, vmlRels.FirstOrDefault(rel => rel.Id == id)))
                        .Where(path => path is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    if (imagePaths.Length > 1)
                        throw new InvalidDataException("The OLE VML shape has multiple internal resources that cannot be restored.");
                    if (imagePaths.Length == 1)
                    {
                        vmlPreview = ReadPart(archive, imagePaths[0]);
                        if (vmlPreview is null)
                            throw new InvalidDataException("The OLE VML preview is missing or exceeds the restoration size limit.");
                        vmlPreviewType = ReadContentType(archive, imagePaths[0]);
                    }
                }
            }
            catch (System.Xml.XmlException ex)
            {
                throw new InvalidDataException("The OLE VML drawing could not be preserved for undo.", ex);
            }
        }

        return new OleObjectSourceCapsule(
            Encoding.UTF8.GetBytes(objectXml.ToString(SaveOptions.DisableFormatting)),
            payload, ReadContentType(archive, payloadPath), preview, model.PreviewContentType ?? ReadContentType(archive, previewPath))
        {
            WorksheetRelationships = objectRels,
            VmlShapeXml = shapeXml,
            VmlPartPath = vmlPath,
            VmlPartBytes = vmlBytes,
            VmlRelationships = vmlRels,
            VmlPreviewBytes = vmlPreview,
            VmlPreviewContentType = vmlPreviewType,
            DrawingAnchor = drawingAnchor,
        };
    }

    private static XElement CopyWithNamespaces(XElement source)
    {
        var copy = new XElement(source);
        foreach (var attribute in source.Ancestors().Attributes().Where(attribute => attribute.IsNamespaceDeclaration))
            if (copy.Attribute(attribute.Name) is null)
                copy.Add(new XAttribute(attribute));
        return copy;
    }

    public static bool Restore(
        ZipArchive archive, string worksheetPath, XElement worksheetRoot, XElement oleObjects,
        XDocument worksheetRels, OleObjectModel model, OleObjectSourceCapsule capsule, bool isSheetClone = false)
    {
        using var objectStream = new MemoryStream(capsule.ObjectXml, writable: false);
        var objectXml = XlsxPackageXmlEditor.LoadXml(objectStream).Root;
        if (objectXml is null || model.ShapeId is not { } shapeId)
            return false;
        var shapeIdText = shapeId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (oleObjects.Descendants(SheetNs + "oleObject").Any(element => (string?)element.Attribute("shapeId") == shapeIdText))
            return true;

        var primaryId = (string?)objectXml.DescendantsAndSelf(SheetNs + "oleObject").FirstOrDefault()?.Attribute(RelNs + "id");
        var previewId = (string?)objectXml.DescendantsAndSelf(SheetNs + "objectPr").FirstOrDefault()?.Attribute(RelNs + "id");
        var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var relationship in capsule.WorksheetRelationships)
        {
            var bytes = relationship.Id == primaryId ? capsule.PayloadBytes :
                relationship.Id == previewId ? capsule.PreviewBytes : null;
            var contentType = relationship.Id == primaryId ? capsule.PayloadContentType :
                relationship.Id == previewId ? capsule.PreviewContentType : null;
            if (!TryAddRelationship(archive, worksheetPath, worksheetRels, relationship, bytes, contentType, out var newId,
                    copyPart: isSheetClone && relationship.Id == primaryId))
                return false;
            replacements[relationship.Id] = newId;
        }
        foreach (var attribute in objectXml.DescendantsAndSelf().Attributes().Where(attribute => attribute.Name.Namespace == RelNs))
            if (replacements.TryGetValue(attribute.Value, out var newId))
                attribute.Value = newId;

        if (capsule.VmlShapeXml is not null &&
            !RestoreVml(archive, worksheetPath, worksheetRoot, worksheetRels, capsule, shapeId, isSheetClone))
            return false;

        if (capsule.DrawingAnchor is { } drawingAnchor)
            XlsxOleDrawingAnchor.Restore(archive, worksheetPath, worksheetRoot, worksheetRels, shapeId, drawingAnchor);

        oleObjects.Add(objectXml);
        return true;
    }

    private static bool RestoreVml(
        ZipArchive archive, string worksheetPath, XElement worksheetRoot, XDocument worksheetRels,
        OleObjectSourceCapsule capsule, uint shapeId, bool isSheetClone)
    {
        var marker = worksheetRoot.Element(SheetNs + "legacyDrawing");
        var markerId = (string?)marker?.Attribute(RelNs + "id");
        var markerRel = worksheetRels.Root?.Elements(PackageRelNs + "Relationship")
            .FirstOrDefault(element => (string?)element.Attribute("Id") == markerId);
        var target = (string?)markerRel?.Attribute("Target");
        var vmlPath = target is null ? null : XlsxPackagePath.ResolveRelationshipTarget(worksheetPath, target);
        XDocument vml;
        if (vmlPath is not null && archive.GetEntry(vmlPath) is { } existing)
        {
            vml = XlsxPackageXmlEditor.LoadXml(existing);
        }
        else
        {
            if (capsule.VmlPartBytes is null || capsule.VmlPartPath is null)
                return false;
            using var source = new MemoryStream(capsule.VmlPartBytes, writable: false);
            vml = XlsxPackageXmlEditor.LoadXml(source);
            // Retain shared VML definitions, but never resurrect other deleted shapes.
            foreach (var shape in vml.Descendants(VmlNs + "shape").ToArray())
                shape.Remove();
            vmlPath = capsule.VmlPartPath;
            if (archive.GetEntry(vmlPath) is not null)
                vmlPath = NextPartPath(archive, "xl/drawings/freexRestoredVml", ".vml");
            var relationship = new OleObjectSourceRelationship("", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/vmlDrawing",
                XlsxPackagePath.GetRelationshipTarget(worksheetPath, vmlPath), null);
            if (!TryAddRelationship(archive, worksheetPath, worksheetRels, relationship, null, null, out var id, allowMissingPart: true))
                return false;
            if (marker is null)
            {
                marker = new XElement(SheetNs + "legacyDrawing");
                XlsxWorksheetElementOrder.Insert(worksheetRoot, marker);
            }
            marker.SetAttributeValue(RelNs + "id", id);
            XlsxPackageXmlEditor.EnsureDefaultContentType(archive, "vml", "application/vnd.openxmlformats-officedocument.vmlDrawing");
        }

        if (XlsxOleVmlIdentity.Find(vml, shapeId) is not null)
            return !isSheetClone;
        if (vml.Root is null || vmlPath is null)
            return false;
        if (markerId is not null && markerRel is not null)
            vmlPath = XlsxWorksheetOleObjectWriter.EnsurePrivateVmlPart(archive, worksheetPath, worksheetRels, markerId, vmlPath);
        var shapeXml = XElement.Parse(capsule.VmlShapeXml!);
        var relIds = shapeXml.DescendantsAndSelf().Attributes()
            .Where(attribute => attribute.Name == RelNs + "id" ||
                attribute.Name == XName.Get("relid", "urn:schemas-microsoft-com:office:office"))
            .Select(attribute => attribute.Value).ToHashSet(StringComparer.Ordinal);
        var relsPath = XlsxPackagePath.GetRelationshipPartPath(vmlPath);
        var vmlRels = archive.GetEntry(relsPath) is { } relEntry
            ? XlsxPackageXmlEditor.LoadXml(relEntry)
            : new XDocument(new XElement(PackageRelNs + "Relationships"));
        foreach (var relationship in capsule.VmlRelationships.Where(rel => relIds.Contains(rel.Id)))
        {
            // VML targets are relative to the original VML part, which may have moved.
            var originalPath = XlsxOleObjectSourceCapsule.InternalPath(capsule.VmlPartPath!, relationship);
            var relocated = originalPath is null ? relationship : relationship with
            {
                Target = XlsxPackagePath.GetRelationshipTarget(vmlPath, originalPath),
            };
            if (!TryAddRelationship(archive, vmlPath, vmlRels, relocated,
                originalPath is null ? null : capsule.VmlPreviewBytes, capsule.VmlPreviewContentType, out var newId))
                return false;
            foreach (var attribute in shapeXml.DescendantsAndSelf().Attributes().Where(attribute => attribute.Value == relationship.Id &&
                (attribute.Name == RelNs + "id" || attribute.Name == XName.Get("relid", "urn:schemas-microsoft-com:office:office"))))
                attribute.Value = newId;
        }
        // A shape can refer to a type defined in the original shared drawing.
        if (capsule.VmlPartBytes is { } originalBytes && (string?)shapeXml.Attribute("type") is { } typeRef && typeRef.StartsWith('#'))
        {
            using var originalStream = new MemoryStream(originalBytes, writable: false);
            var original = XlsxPackageXmlEditor.LoadXml(originalStream);
            var typeId = typeRef[1..];
            var type = original.Descendants(VmlNs + "shapetype").FirstOrDefault(element => (string?)element.Attribute("id") == typeId);
            if (type is not null && !vml.Descendants(VmlNs + "shapetype").Any(element => (string?)element.Attribute("id") == typeId))
                vml.Root.AddFirst(new XElement(type));
        }
        vml.Root.Add(shapeXml);
        XlsxPackageXmlEditor.ReplaceXml(archive, vmlPath, vml);
        if (relIds.Count > 0)
            XlsxPackageXmlEditor.ReplaceXml(archive, relsPath, vmlRels);
        return true;
    }

    private static bool TryAddRelationship(
        ZipArchive archive, string sourcePath, XDocument rels, OleObjectSourceRelationship relationship,
        byte[]? bytes, string? contentType, out string id, bool allowMissingPart = false, bool copyPart = false)
    {
        id = "";
        var target = relationship.Target;
        var path = InternalPath(sourcePath, relationship);
        if (path is not null && !allowMissingPart)
        {
            var existing = archive.GetEntry(path);
            if (copyPart || existing is null || (bytes is not null && !PartEquals(existing, bytes)))
            {
                if (bytes is null)
                    return false;
                if (copyPart || existing is not null)
                {
                    var extension = Path.GetExtension(path);
                    path = NextPartPath(archive, "xl/embeddings/freexRestoredOle", extension.Length > 0 ? extension : ".bin");
                    target = XlsxPackagePath.GetRelationshipTarget(sourcePath, path);
                }
                var entry = archive.CreateEntry(path);
                using (var stream = entry.Open())
                    stream.Write(bytes);
                if (!string.IsNullOrWhiteSpace(contentType))
                    XlsxPackageXmlEditor.EnsureSpecificContentType(archive, "/" + path, contentType);
            }
        }
        id = XlsxPackageXmlEditor.NextRelationshipId(rels, PackageRelNs);
        rels.Root!.Add(new XElement(PackageRelNs + "Relationship",
            new XAttribute("Id", id), new XAttribute("Type", relationship.Type), new XAttribute("Target", target),
            relationship.TargetMode is null ? null : new XAttribute("TargetMode", relationship.TargetMode)));
        return true;
    }

    private static bool PartEquals(ZipArchiveEntry entry, byte[] bytes)
    {
        using var stream = entry.Open();
        var buffer = new byte[81920];
        var offset = 0;
        int count;
        while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (count > bytes.Length - offset || !buffer.AsSpan(0, count).SequenceEqual(bytes.AsSpan(offset, count)))
                return false;
            offset += count;
        }
        return offset == bytes.Length;
    }

    private static string NextPartPath(ZipArchive archive, string prefix, string extension)
    {
        var index = 1;
        while (archive.GetEntry(prefix + index + extension) is not null)
            index++;
        return prefix + index + extension;
    }

    internal static OleObjectSourceRelationship[] ReadRelationships(ZipArchive archive, string partPath)
    {
        if (archive.GetEntry(XlsxPackagePath.GetRelationshipPartPath(partPath)) is not { } entry)
            return [];
        var xml = XlsxPackageXmlEditor.LoadXml(entry);
        return xml.Root?.Elements(PackageRelNs + "Relationship")
            .Where(element => element.Attribute("Id") is not null && element.Attribute("Type") is not null &&
                              element.Attribute("Target") is not null)
            .Select(element => new OleObjectSourceRelationship(
                (string)element.Attribute("Id")!, (string)element.Attribute("Type")!,
                (string)element.Attribute("Target")!, (string?)element.Attribute("TargetMode")))
            .ToArray() ?? [];
    }

    internal static string? InternalPath(string sourcePart, OleObjectSourceRelationship? rel) =>
        rel is null || string.Equals(rel.TargetMode, "External", StringComparison.OrdinalIgnoreCase)
            ? null : XlsxPackagePath.ResolveRelationshipTarget(sourcePart, rel.Target);

    internal static byte[]? ReadPart(ZipArchive archive, string? path)
    {
        if (path is null || archive.GetEntry(path) is not { } entry)
            return null;
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int count;
        while ((count = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + count > MaxPartBytes)
                return null;
            buffer.Write(chunk, 0, count);
        }
        if (buffer.Length == 0)
            return null;
        return buffer.ToArray();
    }

    internal static string? ReadContentType(ZipArchive archive, string? path)
    {
        if (path is null || archive.GetEntry("[Content_Types].xml") is not { } entry)
            return null;
        var root = XlsxPackageXmlEditor.LoadXml(entry).Root;
        var specific = root?.Elements(ContentNs + "Override").FirstOrDefault(element =>
            string.Equals((string?)element.Attribute("PartName"), "/" + path, StringComparison.OrdinalIgnoreCase));
        return (string?)specific?.Attribute("ContentType") ??
            (string?)root?.Elements(ContentNs + "Default").FirstOrDefault(element =>
                string.Equals((string?)element.Attribute("Extension"), Path.GetExtension(path).TrimStart('.'),
                    StringComparison.OrdinalIgnoreCase))?.Attribute("ContentType");
    }
}
