using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Authors new embedded Package objects and their cached worksheet preview images.</summary>
internal static class XlsxWorksheetOleObjectWriter
{
    private static readonly XNamespace WorksheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string OleRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/oleObject";
    private const string ImageRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    private const string OleContentType = "application/vnd.openxmlformats-officedocument.oleObject";

    public static void Save(Stream packageStream, Workbook workbook, XlsxWorkbookWorksheetPathMap? pathMap, bool sourcePackageCaptured)
    {
        ArgumentNullException.ThrowIfNull(packageStream);
        ArgumentNullException.ThrowIfNull(workbook);
        packageStream.Position = 0;
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);
        Save(archive, workbook, pathMap ?? XlsxWorkbookWorksheetPathMap.TryCreate(archive), sourcePackageCaptured);
    }

    private static void Save(ZipArchive archive, Workbook workbook, XlsxWorkbookWorksheetPathMap? pathMap, bool sourcePackageCaptured)
    {
        if (pathMap is null)
            throw new InvalidDataException("The worksheet paths for OLE objects could not be resolved.");

        var objectIndex = NextIndex(archive, "xl/embeddings/freexOleObject", ".bin");
        var imageIndex = NextIndex(archive, "xl/media/freexOlePreview", ".png");
        foreach (var sheet in workbook.Sheets)
        {
            var pending = sheet.OleObjects.Where(item => !item.IsSourceLoaded).ToArray();
            var moved = sheet.OleObjects.Where(item => item.IsSourceLoaded && item.IsAnchorDirty).ToArray();
            var visibilityChanged = sheet.OleObjects.Where(item => item.IsSourceLoaded && item.IsVisibilityDirty).ToArray();
            var nameChanged = sheet.OleObjects.Where(item => item.IsSourceLoaded && item.IsNameDirty).ToArray();
            var printChanged = sheet.OleObjects.Where(item => item.IsSourceLoaded && item.SourceXlsxPrintObject != item.PrintObject).ToArray();
            if (pending.Length == 0 && moved.Length == 0 && visibilityChanged.Length == 0 && nameChanged.Length == 0 && printChanged.Length == 0 && sheet.DeletedOleObjectShapeIds.Count == 0)
                continue;
            if (!pathMap.SheetPathsByName.TryGetValue(sheet.Name, out var worksheetPath))
                throw new InvalidDataException("The worksheet for an OLE object could not be resolved.");

            var worksheetEntry = archive.GetEntry(worksheetPath);
            if (worksheetEntry is null)
                continue;
            var worksheetXml = XlsxPackageXmlEditor.LoadXml(worksheetEntry);
            var root = worksheetXml.Root;
            if (root is null)
                continue;

            var relsPath = XlsxPackagePath.GetRelationshipPartPath(worksheetPath);
            var relsXml = archive.GetEntry(relsPath) is { } relsEntry
                ? XlsxPackageXmlEditor.LoadXml(relsEntry)
                : new XDocument(new XElement(PackageRelNs + "Relationships"));
            var oleObjects = root.Element(WorksheetNs + "oleObjects");
            if (oleObjects is null)
            {
                oleObjects = new XElement(WorksheetNs + "oleObjects");
                XlsxWorksheetElementOrder.Insert(root, oleObjects);
            }
            root.SetAttributeValue(XNamespace.Xmlns + "r", RelNs.NamespaceName);

            foreach (var shapeId in sheet.DeletedOleObjectShapeIds)
            {
                var element = XlsxFormControlMapper.EnumerateDescendantsThroughAlternateContent(oleObjects, WorksheetNs + "oleObject")
                    .FirstOrDefault(candidate => (string?)candidate.Attribute("shapeId") == shapeId.ToString(CultureInfo.InvariantCulture));
                if (sheet.DeletedOleObjects.TryGetValue(shapeId, out var deleted) &&
                    deleted.SourceCapsule is null)
                {
                    if (element is not null)
                        deleted.SourceCapsule = XlsxOleObjectSourceCapsule.Capture(archive, worksheetPath, element, deleted);
                    else if (deleted.IsSourceLoaded)
                        throw new InvalidDataException("The deleted OLE object could not be located in the source package.");
                }
                // Other compatibility-branch resources are retained in the package
                // because the capsule stores bytes only for the primary and preview.
                HashSet<string>? capturedParts = null;
                if (deleted?.SourceCapsule is not null && element is not null)
                {
                    capturedParts = new HashSet<string>(StringComparer.Ordinal);
                    if ((string?)element.Attribute(RelNs + "id") is { } primaryId)
                        capturedParts.Add(primaryId);
                    if ((string?)element.Element(WorksheetNs + "objectPr")?.Attribute(RelNs + "id") is { } previewId)
                        capturedParts.Add(previewId);
                }
                if (element is not null)
                    XlsxOleDrawingAnchor.Remove(archive, worksheetPath, root, relsXml, shapeId);
                RemoveObject(archive, worksheetPath, root, oleObjects, relsXml, shapeId, capturedParts);
            }
            foreach (var shapeId in pending.Where(item => item.SourceCapsule is null && item.ShapeId.HasValue)
                .Select(item => item.ShapeId!.Value).Distinct())
                RemoveAuthoredObject(archive, worksheetPath, oleObjects, relsXml, shapeId);

            foreach (var item in moved)
                XlsxWorksheetOleObjectAnchorWriter.Save(archive, worksheetPath, root, relsXml, item, sheet);
            foreach (var item in visibilityChanged)
                XlsxOleObjectVisibility.Save(archive, worksheetPath, root, relsXml, item);
            foreach (var item in nameChanged)
                XlsxOleObjectName.Save(archive, worksheetPath, root, relsXml, item);
            foreach (var item in printChanged)
                XlsxOleObjectPrint.Save(archive, worksheetPath, root, relsXml, item);

            foreach (var item in pending)
            {
                if (item.SourceCapsule is { } capsule)
                {
                    if (item.SourceObjectForClone is not null && item.ShapeId is { } cloneShapeId)
                    {
                        // Sheet replay may already have copied the source worksheet's
                        // OLE markup. Replace that inherited instance with an independent
                        // payload and drawing representation for this clone.
                        var inherited = XlsxFormControlMapper.EnumerateDescendantsThroughAlternateContent(oleObjects, WorksheetNs + "oleObject")
                            .Where(element => (string?)element.Attribute("shapeId") == cloneShapeId.ToString(CultureInfo.InvariantCulture))
                            .ToArray();
                        if (inherited.Length > 1)
                            throw new InvalidDataException("The inherited OLE object is ambiguous.");
                        if (inherited.Length == 1)
                        {
                            XlsxOleDrawingAnchor.Remove(archive, worksheetPath, root, relsXml, cloneShapeId);
                            // Do not delete any inherited package parts. Other worksheets
                            // may still reference them.
                            RemoveObject(archive, worksheetPath, root, oleObjects, relsXml, cloneShapeId, []);
                        }
                    }
                    if (!XlsxOleObjectSourceCapsule.Restore(archive, worksheetPath, root, oleObjects, relsXml, item, capsule,
                            isSheetClone: item.SourceObjectForClone is not null))
                        throw new InvalidDataException("The original OLE object package could not be restored.");
                    if (item.IsAnchorDirty)
                        XlsxWorksheetOleObjectAnchorWriter.Save(archive, worksheetPath, root, relsXml, item, sheet);
                    if (item.IsVisibilityDirty)
                        XlsxOleObjectVisibility.Save(archive, worksheetPath, root, relsXml, item);
                    if (item.IsNameDirty)
                        XlsxOleObjectName.Save(archive, worksheetPath, root, relsXml, item);
                    if (item.SourceXlsxPrintObject != item.PrintObject)
                        XlsxOleObjectPrint.Save(archive, worksheetPath, root, relsXml, item);
                    item.IsSourceLoaded = sourcePackageCaptured;
                    continue;
                }

                if (item.EmbeddedPackageBytes is not { Length: > 0 } payload ||
                    item.PreviewImageBytes is not { Length: > 0 } preview ||
                    item.Anchor is not { } anchor)
                    continue;

                if (!item.IsVisible)
                    throw new InvalidDataException("A newly authored OLE object's visibility cannot safely be changed.");
                if (item.IsNameDirty)
                    throw new InvalidDataException("A newly authored OLE object's drawing name cannot safely be changed.");

                var shapeId = item.ShapeId ?? NextShapeId(root);
                var olePath = $"xl/embeddings/freexOleObject{objectIndex++}.bin";
                var imagePath = $"xl/media/freexOlePreview{imageIndex++}.png";
                WritePart(archive, olePath, payload);
                WritePart(archive, imagePath, preview);
                XlsxPackageXmlEditor.EnsureSpecificContentType(archive, "/" + olePath, OleContentType);
                XlsxPackageXmlEditor.EnsureDefaultContentType(archive, "png", "image/png");

                var oleRelId = AddRelationship(relsXml, worksheetPath, olePath, OleRelationshipType);
                var imageRelId = AddRelationship(relsXml, worksheetPath, imagePath, ImageRelationshipType);
                oleObjects.Add(new XElement(
                    WorksheetNs + "oleObject",
                    new XAttribute("progId", item.ProgId ?? OlePackagePayloadBuilder.ProgId),
                    new XAttribute("dvAspect", item.DisplayAsIcon ? "DVASPECT_ICON" : "DVASPECT_CONTENT"),
                    new XAttribute("shapeId", shapeId),
                    new XAttribute(RelNs + "id", oleRelId),
                    new XElement(
                        WorksheetNs + "objectPr",
                        string.IsNullOrWhiteSpace(item.FileName) ? null : new XAttribute("altText", item.FileName),
                        new XAttribute("defaultSize", "0"),
                        item.PrintObject ? null : new XAttribute("print", "0"),
                        new XAttribute("autoFill", "0"),
                        new XAttribute("autoLine", "0"),
                        new XAttribute(RelNs + "id", imageRelId),
                        new XElement(
                            WorksheetNs + "anchor",
                            new XAttribute("moveWithCells", "1"),
                            new XAttribute("sizeWithCells", "1"),
                            Marker("from", anchor.From),
                            Marker("to", anchor.To)))));
                item.ShapeId = shapeId;
                item.IsSourceLoaded = sourcePackageCaptured;
            }

            if (!oleObjects.HasElements)
                oleObjects.Remove();
            if (!sourcePackageCaptured)
            {
                sheet.DeletedOleObjectShapeIds.Clear();
                sheet.DeletedOleObjects.Clear();
            }
            XlsxPackageXmlEditor.ReplaceXml(archive, worksheetPath, worksheetXml);
            XlsxPackageXmlEditor.ReplaceXml(archive, relsPath, relsXml);
        }
    }

    private static XElement Marker(string name, DrawingAnchorPoint point) =>
        new(WorksheetNs + name,
            new XElement(DrawingNs + "col", point.Column),
            new XElement(DrawingNs + "colOff", point.ColumnOffsetEmu),
            new XElement(DrawingNs + "row", point.Row),
            new XElement(DrawingNs + "rowOff", point.RowOffsetEmu));

    private static string AddRelationship(XDocument relsXml, string sourcePart, string targetPart, string type)
    {
        var id = XlsxPackageXmlEditor.NextRelationshipId(relsXml, PackageRelNs);
        relsXml.Root!.Add(new XElement(
            PackageRelNs + "Relationship",
            new XAttribute("Id", id),
            new XAttribute("Type", type),
            new XAttribute("Target", XlsxPackagePath.GetRelationshipTarget(sourcePart, targetPart))));
        return id;
    }

    private static void WritePart(ZipArchive archive, string path, byte[] bytes)
    {
        archive.GetEntry(path)?.Delete();
        var entry = archive.CreateEntry(path);
        using var stream = entry.Open();
        stream.Write(bytes);
    }

    private static int NextIndex(ZipArchive archive, string prefix, string suffix)
    {
        var max = 0;
        foreach (var entry in archive.Entries)
        {
            var path = XlsxPackagePath.NormalizeEntryPath(entry);
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                !path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                continue;
            var numeric = path.AsSpan(prefix.Length, path.Length - prefix.Length - suffix.Length);
            if (int.TryParse(numeric, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
                max = Math.Max(max, index);
        }
        return max + 1;
    }

    private static void RemoveAuthoredObject(
        ZipArchive archive, string worksheetPath, XElement oleObjects, XDocument relsXml, uint shapeId)
    {
        var element = oleObjects.Elements(WorksheetNs + "oleObject")
            .FirstOrDefault(candidate => (string?)candidate.Attribute("shapeId") == shapeId.ToString(CultureInfo.InvariantCulture));
        var oleRelId = (string?)element?.Attribute(RelNs + "id");
        var oleRelationship = FindRelationship(relsXml, oleRelId);
        var olePath = GetInternalTarget(worksheetPath, oleRelationship);
        if (element is null || olePath is null ||
            !olePath.StartsWith("xl/embeddings/freexOleObject", StringComparison.OrdinalIgnoreCase))
            return;

        var imageRelId = (string?)element.Element(WorksheetNs + "objectPr")?.Attribute(RelNs + "id");
        var imageRelationship = FindRelationship(relsXml, imageRelId);
        var imagePath = GetInternalTarget(worksheetPath, imageRelationship);
        element.Remove();
        var root = oleObjects.Document?.Root;
        if (imagePath?.StartsWith("xl/media/freexOlePreview", StringComparison.OrdinalIgnoreCase) == true &&
            root?.DescendantsAndSelf().Attributes().Any(attr => attr.Name.Namespace == RelNs && attr.Value == imageRelId) != true)
        {
            imageRelationship!.Remove();
            if (!HasOtherRelationshipToPart(archive, worksheetPath, relsXml, imagePath))
            {
                archive.GetEntry(imagePath)?.Delete();
                OpcMediaTypes.RemoveOverrideContentTypes(archive, [imagePath]);
            }
        }
        if (root?.DescendantsAndSelf().Attributes().Any(attr => attr.Name.Namespace == RelNs && attr.Value == oleRelId) != true)
        {
            oleRelationship!.Remove();
            if (!HasOtherRelationshipToPart(archive, worksheetPath, relsXml, olePath))
            {
                archive.GetEntry(olePath)?.Delete();
                OpcMediaTypes.RemoveOverrideContentTypes(archive, [olePath]);
            }
        }
    }

    private static void RemoveObject(
        ZipArchive archive, string worksheetPath, XElement worksheetRoot, XElement oleObjects,
        XDocument relsXml, uint shapeId, HashSet<string>? capturedParts)
    {
        var id = shapeId.ToString(CultureInfo.InvariantCulture);
        var matches = oleObjects.Descendants(WorksheetNs + "oleObject")
            .Where(element => (string?)element.Attribute("shapeId") == id).ToArray();
        if (matches.Length == 0)
            return;

        var relationshipIds = matches.SelectMany(element => element.DescendantsAndSelf().Attributes())
            .Where(attribute => attribute.Name.Namespace == RelNs)
            .Select(attribute => attribute.Value).Distinct().ToArray();
        foreach (var element in matches)
            element.Remove();

        // Excel may wrap the same object in Choice and Fallback branches. Remove the
        // empty wrapper only when it contains no remaining worksheet objects.
        XNamespace mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
        foreach (var wrapper in oleObjects.Elements(mc + "AlternateContent").ToArray())
            if (!wrapper.Descendants(WorksheetNs + "oleObject").Any())
                wrapper.Remove();

        foreach (var relationshipId in relationshipIds)
        {
            if (worksheetRoot.DescendantsAndSelf().Attributes()
                .Any(attribute => attribute.Name.Namespace == RelNs && attribute.Value == relationshipId))
                continue;
            var relationship = FindRelationship(relsXml, relationshipId);
            if (relationship is null)
                continue;
            var target = GetInternalTarget(worksheetPath, relationship);
            var type = (string?)relationship.Attribute("Type");
            relationship.Remove();
            // Imported parts can be shared by other sheets or relationships. Keep
            // their bytes; remove only parts allocated by our own writer.
            if (target is not null &&
                (capturedParts is null || capturedParts.Contains(relationshipId)) &&
                ((type == OleRelationshipType && target.StartsWith("xl/embeddings/freexOleObject", StringComparison.OrdinalIgnoreCase)) ||
                 (type == ImageRelationshipType && target.StartsWith("xl/media/freexOlePreview", StringComparison.OrdinalIgnoreCase))) &&
                !HasOtherRelationshipToPart(archive, worksheetPath, relsXml, target))
            {
                archive.GetEntry(target)?.Delete();
                OpcMediaTypes.RemoveOverrideContentTypes(archive, [target]);
            }
        }

        // Legacy OLE previews share a VML drawing with comments and form controls.
        // Remove only the shape whose id belongs to this OLE object.
        if (worksheetRoot.Descendants(WorksheetNs + "control").Any(element => (string?)element.Attribute("shapeId") == id))
            return;
        var legacyId = (string?)worksheetRoot.Element(WorksheetNs + "legacyDrawing")?.Attribute(RelNs + "id");
        var legacyPath = GetInternalTarget(worksheetPath, FindRelationship(relsXml, legacyId));
        if (legacyPath is null || archive.GetEntry(legacyPath) is not { } entry)
            return;
        XDocument vml;
        try { vml = XlsxPackageXmlEditor.LoadXml(entry); }
        catch (System.Xml.XmlException) { return; }
        var shape = XlsxOleVmlIdentity.Find(vml, shapeId);
        if (shape is null)
            return;
        if (shape.Ancestors(XName.Get("group", "urn:schemas-microsoft-com:vml")).Any())
            throw new InvalidDataException("The grouped OLE VML shape cannot safely be removed.");
        var privatePath = EnsurePrivateVmlPart(archive, worksheetPath, relsXml, legacyId!, legacyPath);
        shape.Remove();
        XlsxPackageXmlEditor.ReplaceXml(archive, privatePath, vml);
    }

    internal static string EnsurePrivateVmlPart(
        ZipArchive archive, string worksheetPath, XDocument worksheetRels, string relationshipId, string vmlPath)
    {
        if (!HasOtherRelationshipToPart(archive, worksheetPath, worksheetRels, vmlPath, relationshipId))
            return vmlPath;

        var directory = vmlPath[..(vmlPath.LastIndexOf('/') + 1)];
        var index = 1;
        string copyPath;
        do { copyPath = directory + "freexOleVml" + index++ + ".vml"; }
        while (archive.GetEntry(copyPath) is not null);
        CopyPart(archive, vmlPath, copyPath);
        var sourceRels = XlsxPackagePath.GetRelationshipPartPath(vmlPath);
        if (archive.GetEntry(sourceRels) is not null)
            CopyPart(archive, sourceRels, XlsxPackagePath.GetRelationshipPartPath(copyPath));
        FindRelationship(worksheetRels, relationshipId)!.SetAttributeValue("Target",
            XlsxPackagePath.GetRelationshipTarget(worksheetPath, copyPath));
        XlsxPackageXmlEditor.EnsureDefaultContentType(archive, "vml", "application/vnd.openxmlformats-officedocument.vmlDrawing");
        return copyPath;
    }

    internal static void CopyPart(ZipArchive archive, string sourcePath, string targetPath)
    {
        using var buffer = new MemoryStream();
        using (var source = archive.GetEntry(sourcePath)!.Open())
            source.CopyTo(buffer);
        using var target = archive.CreateEntry(targetPath).Open();
        buffer.Position = 0;
        buffer.CopyTo(target);
    }

    internal static bool HasOtherRelationshipToPart(
        ZipArchive archive, string worksheetPath, XDocument worksheetRels, string target, string? excludedId = null)
    {
        foreach (var relationship in worksheetRels.Root!.Elements(PackageRelNs + "Relationship"))
            if ((string?)relationship.Attribute("Id") != excludedId &&
                string.Equals(GetInternalTarget(worksheetPath, relationship), target, StringComparison.OrdinalIgnoreCase))
                return true;
        foreach (var entry in archive.Entries.Where(entry => entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            if (string.Equals(entry.FullName, XlsxPackagePath.GetRelationshipPartPath(worksheetPath), StringComparison.OrdinalIgnoreCase))
                continue;
            var path = entry.FullName;
            var marker = path.LastIndexOf("/_rels/", StringComparison.OrdinalIgnoreCase);
            if (marker < 0)
                continue;
            var source = path[..marker] + "/" + path[(marker + 7)..^5];
            try
            {
                var xml = XlsxPackageXmlEditor.LoadXml(entry);
                if (xml.Root?.Elements(PackageRelNs + "Relationship").Any(rel =>
                    string.Equals(GetInternalTarget(source, rel), target, StringComparison.OrdinalIgnoreCase)) == true)
                    return true;
            }
            catch (System.Xml.XmlException) { return true; }
        }
        return false;
    }

    private static XElement? FindRelationship(XDocument relsXml, string? id) =>
        id is null ? null : relsXml.Root?.Elements(PackageRelNs + "Relationship")
            .FirstOrDefault(relationship => (string?)relationship.Attribute("Id") == id);

    private static string? GetInternalTarget(string sourcePart, XElement? relationship) =>
        relationship?.Attribute("Target")?.Value is { Length: > 0 } target &&
        !string.Equals((string?)relationship.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase)
            ? XlsxPackagePath.ResolveRelationshipTarget(sourcePart, target)
            : null;

    private static uint NextShapeId(XElement worksheetRoot)
    {
        var max = worksheetRoot.Descendants().Attributes("shapeId")
            .Select(attribute => uint.TryParse(attribute.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 1024u)
            .DefaultIfEmpty(1024u)
            .Max();
        return checked(max + 1);
    }
}
