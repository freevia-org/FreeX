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
            return;

        var objectIndex = NextIndex(archive, "xl/embeddings/freexOleObject", ".bin");
        var imageIndex = NextIndex(archive, "xl/media/freexOlePreview", ".png");
        foreach (var sheet in workbook.Sheets)
        {
            var pending = sheet.OleObjects.Where(item => !item.IsSourceLoaded).ToArray();
            if ((pending.Length == 0 && sheet.DeletedAuthoredOleObjectShapeIds.Count == 0) ||
                !pathMap.SheetPathsByName.TryGetValue(sheet.Name, out var worksheetPath))
                continue;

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

            foreach (var shapeId in sheet.DeletedAuthoredOleObjectShapeIds.Concat(
                         pending.Where(item => item.ShapeId.HasValue).Select(item => item.ShapeId!.Value)).Distinct())
                RemoveAuthoredObject(archive, worksheetPath, oleObjects, relsXml, shapeId);

            foreach (var item in pending)
            {
                if (item.EmbeddedPackageBytes is not { Length: > 0 } payload ||
                    item.PreviewImageBytes is not { Length: > 0 } preview ||
                    item.Anchor is not { } anchor)
                    continue;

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
            sheet.DeletedAuthoredOleObjectShapeIds.Clear();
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
        if (imagePath?.StartsWith("xl/media/freexOlePreview", StringComparison.OrdinalIgnoreCase) == true)
        {
            archive.GetEntry(imagePath)?.Delete();
            imageRelationship!.Remove();
        }
        archive.GetEntry(olePath)?.Delete();
        OpcMediaTypes.RemoveOverrideContentTypes(archive, [olePath]);
        oleRelationship!.Remove();
        element.Remove();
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
