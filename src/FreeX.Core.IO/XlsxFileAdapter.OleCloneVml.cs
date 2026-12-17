using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

public sealed partial class XlsxFileAdapter
{
    // Source replay can retain an original sheet's legacyDrawing marker without
    // its relationship when a sheet sharing that VML was duplicated.
    private static void RestoreCloneSharedOleVmlRelationships(Workbook workbook, Stream package, XlsxSourcePackage sourcePackage)
    {
        var clonePaths = workbook.Sheets.SelectMany(sheet => sheet.OleObjects)
            .Where(item => item.SourceObjectForClone is not null)
            .Select(item => item.SourceCapsule?.VmlPartPath)
            .OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (clonePaths.Count == 0 || !OleSourceLocations.TryGetValue(workbook, out var locations))
            return;

        XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace packageNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        const string vmlType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/vmlDrawing";
        using var source = sourcePackage.OpenRead();
        using var original = new ZipArchive(source, ZipArchiveMode.Read);
        package.Position = 0;
        using var archive = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true);
        var paths = XlsxWorkbookWorksheetPathMap.TryCreate(archive);
        if (paths is null)
            return;
        var restored = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in workbook.Sheets.Where(sheet => sheet.OleObjects.Count > 0 &&
                     sheet.OleObjects.All(item => item.SourceObjectForClone is null)))
        {
            if (!paths.SheetPathsByName.TryGetValue(sheet.Name, out var path) || archive.GetEntry(path) is not { } entry)
                continue;
            var worksheet = XlsxPackageXmlEditor.LoadXml(entry);
            var marker = worksheet.Root?.Element(OleSheetNs + "legacyDrawing");
            if (marker is null)
                continue;
            var relsPath = XlsxPackagePath.GetRelationshipPartPath(path);
            var rels = archive.GetEntry(relsPath) is { } relEntry
                ? XlsxPackageXmlEditor.LoadXml(relEntry)
                : new XDocument(new XElement(packageNs + "Relationships"));
            var markerId = (string?)marker.Attribute(relNs + "id");
            var current = rels.Root?.Elements(packageNs + "Relationship")
                .SingleOrDefault(element => (string?)element.Attribute("Id") == markerId);
            var target = (string?)current?.Attribute("Target");
            if ((string?)current?.Attribute("Type") == vmlType && target is not null &&
                (string?)current?.Attribute("TargetMode") != "External" &&
                archive.GetEntry(XlsxPackagePath.ResolveRelationshipTarget(path, target)) is not null)
                continue;

            var sourcePaths = sheet.OleObjects.Where(locations.ContainsKey).Select(item => locations[item])
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (sourcePaths.Length != 1 || original.GetEntry(sourcePaths[0]) is not { } originalEntry)
                continue;
            var originalSheet = XlsxPackageXmlEditor.LoadXml(originalEntry);
            var originalId = (string?)originalSheet.Root?.Element(OleSheetNs + "legacyDrawing")?.Attribute(relNs + "id");
            var originalRel = XlsxOleObjectSourceCapsule.ReadRelationships(original, sourcePaths[0])
                .SingleOrDefault(relationship => relationship.Id == originalId);
            var originalVml = XlsxOleObjectSourceCapsule.InternalPath(sourcePaths[0], originalRel);
            if (originalRel?.Type != vmlType || originalVml is null || !clonePaths.Contains(originalVml))
                continue;
            if (sheet.DeletedOleObjectShapeIds.Count > 0 ||
                sheet.OleObjects.Any(item => item.IsAnchorDirty || item.IsVisibilityDirty || item.IsNameDirty ||
                    item.SourceXlsxPrintObject != item.PrintObject))
                throw new InvalidDataException("A modified worksheet's missing OLE VML relationship cannot safely be restored.");

            RestoreOriginalOlePayloadRelationships(original, archive, sourcePaths[0], originalSheet, path, worksheet, rels, relNs, packageNs);
            if (!restored.TryGetValue(originalVml, out var restoredVml))
            {
                restoredVml = CopyCloneSharedVml(original, archive, originalVml, packageNs);
                restored.Add(originalVml, restoredVml);
            }
            var id = XlsxPackageXmlEditor.NextRelationshipId(rels, packageNs);
            rels.Root!.Add(new XElement(packageNs + "Relationship", new XAttribute("Id", id),
                new XAttribute("Type", vmlType), new XAttribute("Target", XlsxPackagePath.GetRelationshipTarget(path, restoredVml))));
            marker.SetAttributeValue(relNs + "id", id);
            XlsxPackageXmlEditor.ReplaceXml(archive, path, worksheet);
            XlsxPackageXmlEditor.ReplaceXml(archive, relsPath, rels);
        }
    }

    private static void RestoreOriginalOlePayloadRelationships(
        ZipArchive original, ZipArchive archive, string sourcePath, XDocument sourceSheet,
        string destinationPath, XDocument worksheet, XDocument rels, XNamespace relNs, XNamespace packageNs)
    {
        var sourceRels = XlsxOleObjectSourceCapsule.ReadRelationships(original, sourcePath)
            .ToDictionary(relationship => relationship.Id, StringComparer.Ordinal);
        var sourceObjects = sourceSheet.Root?.Element(OleSheetNs + "oleObjects");
        var outputObjects = worksheet.Root?.Element(OleSheetNs + "oleObjects");
        if (sourceObjects is null || outputObjects is null)
            throw new InvalidDataException("The original OLE worksheet cannot be matched.");
        var sourceByShape = XlsxFormControlMapper.EnumerateDescendantsThroughAlternateContent(sourceObjects, OleSheetNs + "oleObject")
            .Where(element => element.Attribute("shapeId") is not null)
            .ToDictionary(element => (string)element.Attribute("shapeId")!, StringComparer.Ordinal);
        foreach (var group in outputObjects.Descendants(OleSheetNs + "oleObject")
                     .Where(element => element.Attribute("shapeId") is not null)
                     .GroupBy(element => (string)element.Attribute("shapeId")!, StringComparer.Ordinal))
        {
            if (!sourceByShape.TryGetValue(group.Key, out var sourceObject))
                throw new InvalidDataException("An original OLE shape is missing from its source worksheet.");
            var sourceId = (string?)sourceObject.Attribute(relNs + "id");
            if (sourceId is null)
                continue; // Pure links have no package relationship.
            if (!sourceRels.TryGetValue(sourceId, out var sourceRel))
                throw new InvalidDataException("The original OLE payload relationship is missing.");

            var sourcePart = XlsxOleObjectSourceCapsule.InternalPath(sourcePath, sourceRel);
            byte[]? sourceBytes = null;
            string target = sourceRel.Target;
            if (sourcePart is not null)
            {
                sourceBytes = XlsxOleObjectSourceCapsule.ReadPart(original, sourcePart) ??
                    throw new InvalidDataException("The original OLE payload is missing or exceeds the restoration size limit.");
                var existing = XlsxOleObjectSourceCapsule.ReadPart(archive, sourcePart);
                var part = sourcePart;
                if (existing is null || !existing.AsSpan().SequenceEqual(sourceBytes))
                {
                    if (archive.GetEntry(part) is not null)
                    {
                        var index = 1;
                        var extension = Path.GetExtension(sourcePart);
                        do { part = "xl/embeddings/freexOriginalOle" + index++ + extension; }
                        while (archive.GetEntry(part) is not null);
                    }
                    var contentType = XlsxOleObjectSourceCapsule.ReadContentType(original, sourcePart) ??
                        throw new InvalidDataException("The original OLE payload has no content type.");
                    using (var stream = archive.CreateEntry(part).Open())
                        stream.Write(sourceBytes);
                    XlsxPackageXmlEditor.EnsureSpecificContentType(archive, "/" + part, contentType);
                }
                target = XlsxPackagePath.GetRelationshipTarget(destinationPath, part);
            }

            var currentId = (string?)group.First().Attribute(relNs + "id");
            var current = rels.Root!.Elements(packageNs + "Relationship")
                .SingleOrDefault(element => (string?)element.Attribute("Id") == currentId);
            // Compare the target identity as well as its bytes. A normalizer may
            // have rebound this object to an identical but independently cloned payload.
            if ((string?)current?.Attribute("Type") == sourceRel.Type &&
                (string?)current?.Attribute("Target") == target &&
                (string?)current?.Attribute("TargetMode") == sourceRel.TargetMode)
                continue;
            var id = XlsxPackageXmlEditor.NextRelationshipId(rels, packageNs);
            rels.Root.Add(new XElement(packageNs + "Relationship", new XAttribute("Id", id),
                new XAttribute("Type", sourceRel.Type), new XAttribute("Target", target),
                sourceRel.TargetMode is null ? null : new XAttribute("TargetMode", sourceRel.TargetMode)));
            foreach (var element in group)
                element.SetAttributeValue(relNs + "id", id);
            if (current is not null && currentId is not null &&
                !worksheet.Descendants().Attributes().Any(attribute => attribute.Name.Namespace == relNs && attribute.Value == currentId))
                current.Remove();
        }
    }

    private static string CopyCloneSharedVml(ZipArchive original, ZipArchive archive, string sourcePath, XNamespace packageNs)
    {
        var bytes = XlsxOleObjectSourceCapsule.ReadPart(original, sourcePath) ??
            throw new InvalidDataException("The shared OLE VML part is missing or exceeds the size limit.");
        var vmlPath = AllocatePart(sourcePath, "freexRestoredOleVml", ".vml");
        var sourceRelsPath = XlsxPackagePath.GetRelationshipPartPath(sourcePath);
        XDocument? rels = original.GetEntry(sourceRelsPath) is { } relsEntry
            ? XlsxPackageXmlEditor.LoadXml(relsEntry) : null;
        var copied = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = bytes.Length;
        foreach (var relationship in rels?.Root?.Elements(packageNs + "Relationship") ?? [])
        {
            if (string.Equals((string?)relationship.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                continue;
            var target = (string?)relationship.Attribute("Target") ??
                throw new InvalidDataException("A shared OLE VML relationship has no target.");
            var resourcePath = XlsxPackagePath.ResolveRelationshipTarget(sourcePath, target);
            if (!copied.TryGetValue(resourcePath, out var resourceCopy))
            {
                var resource = XlsxOleObjectSourceCapsule.ReadPart(original, resourcePath) ??
                    throw new InvalidDataException("A shared OLE VML resource is missing or exceeds the size limit.");
                totalBytes += resource.Length;
                if (totalBytes > 128L * 1024 * 1024)
                    throw new InvalidDataException("The shared OLE VML graph exceeds the restoration size limit.");
                if (original.GetEntry(XlsxPackagePath.GetRelationshipPartPath(resourcePath)) is { } nested &&
                    XlsxPackageXmlEditor.LoadXml(nested).Root?.Elements(packageNs + "Relationship").Any() == true)
                    throw new InvalidDataException("A shared OLE VML resource has unsupported nested relationships.");
                var contentType = XlsxOleObjectSourceCapsule.ReadContentType(original, resourcePath) ??
                    throw new InvalidDataException("A shared OLE VML resource has no content type.");
                resourceCopy = AllocatePart(resourcePath, "freexRestoredOleVmlResource", Path.GetExtension(resourcePath));
                WritePart(resourceCopy, resource);
                XlsxPackageXmlEditor.EnsureSpecificContentType(archive, "/" + resourceCopy, contentType);
                copied.Add(resourcePath, resourceCopy);
            }
            relationship.SetAttributeValue("Target", XlsxPackagePath.GetRelationshipTarget(vmlPath, resourceCopy));
        }
        WritePart(vmlPath, bytes);
        XlsxPackageXmlEditor.EnsureDefaultContentType(archive, "vml", "application/vnd.openxmlformats-officedocument.vmlDrawing");
        if (rels is not null)
            XlsxPackageXmlEditor.ReplaceXml(archive, XlsxPackagePath.GetRelationshipPartPath(vmlPath), rels);
        return vmlPath;

        string AllocatePart(string nearPath, string prefix, string extension)
        {
            var directory = nearPath[..(nearPath.LastIndexOf('/') + 1)];
            var index = 1;
            string candidate;
            do { candidate = directory + prefix + index++ + extension; }
            while (archive.GetEntry(candidate) is not null);
            return candidate;
        }

        void WritePart(string path, byte[] data)
        {
            using var stream = archive.CreateEntry(path).Open();
            stream.Write(data);
        }
    }
}
