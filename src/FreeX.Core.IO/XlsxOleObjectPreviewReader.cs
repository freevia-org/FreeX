using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Reads the worksheet <c>oleObjects</c> block into display-only <see cref="OleObjectModel"/>s so the
/// cached preview picture of each embedded or linked object can be drawn, as Excel does. Modern files
/// carry the picture and anchor on <c>oleObject/objectPr</c> (inside an <c>mc:AlternateContent</c>
/// Choice); older files only point at a legacy VML shape whose <c>v:imagedata</c> holds the picture
/// and whose <c>x:ClientData/x:Anchor</c> holds the position. Both forms are handled. The OLE parts
/// are preserved verbatim elsewhere, so nothing read here is written back.
/// </summary>
internal static class XlsxOleObjectPreviewReader
{
    private static readonly XNamespace WorksheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace VmlNs = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace OfficeVmlNs = "urn:schemas-microsoft-com:office:office";
    private static readonly XNamespace ExcelVmlNs = "urn:schemas-microsoft-com:office:excel";

    /// <summary>Largest preview picture kept in memory; bigger parts are skipped.</summary>
    internal const long MaxPreviewBytes = 32L * 1024 * 1024;

    public static IReadOnlyList<OleObjectModel> ReadWorksheet(
        ZipArchive archive,
        string worksheetPath,
        XDocument worksheetXml,
        XlsxWorksheetDrawingPackageParts? drawingParts = null)
    {
        var root = worksheetXml.Root;
        var oleObjectsElement = root?.Element(WorksheetNs + "oleObjects");
        if (oleObjectsElement is null)
            return [];

        var oleElements = XlsxFormControlMapper
            .EnumerateDescendantsThroughAlternateContent(oleObjectsElement, WorksheetNs + "oleObject")
            .ToList();
        if (oleElements.Count == 0)
            return [];

        Dictionary<string, string> worksheetRels;
        try
        {
            worksheetRels = XlsxRelationshipReader.LoadTargets(
                archive,
                XlsxPackagePath.GetRelationshipPartPath(worksheetPath),
                worksheetPath,
                PackageRelNs);
        }
        catch
        {
            return [];
        }

        var visibility = XlsxOleObjectVisibility.Load(archive, root!,
            id => worksheetRels.GetValueOrDefault(id));
        var print = XlsxOleObjectPrint.Load(archive, root!,
            id => worksheetRels.GetValueOrDefault(id));
        var names = XlsxOleObjectName.Load(archive, root!,
            id => worksheetRels.GetValueOrDefault(id));
        var stacking = XlsxOleObjectStacking.Load(archive, root!,
            id => worksheetRels.GetValueOrDefault(id), drawingParts);
        var legacyId = (string?)root!.Element(WorksheetNs + "legacyDrawing")?.Attribute(RelNs + "id");
        var legacyPath = legacyId is null ? null : worksheetRels.GetValueOrDefault(legacyId);
        var objects = new List<OleObjectModel>(oleElements.Count);
        foreach (var oleElement in oleElements)
        {
            try
            {
                var item = ReadObject(archive, legacyPath, oleElement, worksheetRels);
                item.PrintObject = print.Read(oleElement, item.ShapeId);
                item.SourceXlsxPrintObject = item.PrintObject;
                var state = visibility.Find(item.ShapeId);
                item.IsVisible = state.IsVisible;
                item.CanSetVisibility = state.CanSet;
                var name = names.Find(item.ShapeId);
                item.ShapeName = name.Name;
                item.CanRename = name.CanRename;
                var order = stacking.Find(item.ShapeId);
                item.DrawingOrderIndex = order.Position;
                item.CanReorder = order.CanReorder;
                objects.Add(item);
            }
            catch
            {
                // One malformed object must not stop the rest of the sheet from loading.
            }
        }

        return objects;
    }

    private static OleObjectModel ReadObject(
        ZipArchive archive,
        string? legacyPath,
        XElement oleElement,
        IReadOnlyDictionary<string, string> worksheetRels)
    {
        var model = new OleObjectModel
        {
            IsSourceLoaded = true,
            ProgId = NullIfWhiteSpace(oleElement.Attribute("progId")?.Value),
            DisplayAsIcon = string.Equals(oleElement.Attribute("dvAspect")?.Value, "DVASPECT_ICON", StringComparison.Ordinal),
            IsLinked = oleElement.Attribute("link") is not null,
        };
        if (uint.TryParse(oleElement.Attribute("shapeId")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var shapeId))
            model.ShapeId = shapeId;

        var objectPr = oleElement.Element(WorksheetNs + "objectPr");
        if (string.Equals(model.ProgId, OlePackagePayloadBuilder.ProgId, StringComparison.OrdinalIgnoreCase))
            model.FileName = NullIfWhiteSpace(objectPr?.Attribute("altText")?.Value);
        if (objectPr?.Element(WorksheetNs + "anchor") is { } anchor)
            model.Anchor = XlsxFormControlMapper.ReadAnchorOffsets(anchor);

        if (objectPr?.Attribute(RelNs + "id")?.Value is { Length: > 0 } imageRelId &&
            worksheetRels.TryGetValue(imageRelId, out var imagePath))
        {
            TryReadImage(archive, imagePath, model);
        }

        if (model.Anchor is null || model.PreviewImageBytes is null)
            ApplyVmlFallback(archive, legacyPath, model);

        return model;
    }

    private static void ApplyVmlFallback(
        ZipArchive archive,
        string? vmlPath,
        OleObjectModel model)
    {
        if (model.ShapeId is not { } shapeId || vmlPath is null || archive.GetEntry(vmlPath) is not { } entry)
            return;
        XDocument vml;
        try { vml = XlsxPackageXmlEditor.LoadXml(entry); }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException) { return; }
        if (!XlsxOleVmlIdentity.TryFind(vml, shapeId, out var shape))
            return;
        if (shape is null)
            return;

        model.Anchor ??= XlsxFormControlMapper.ParseVmlAnchor(
            shape.Element(ExcelVmlNs + "ClientData")?.Element(ExcelVmlNs + "Anchor")?.Value);

        if (model.PreviewImageBytes is not null)
            return;

        var imageData = shape.Element(VmlNs + "imagedata");
        var relId = imageData?.Attribute(OfficeVmlNs + "relid")?.Value ?? imageData?.Attribute(RelNs + "id")?.Value;
        if (string.IsNullOrWhiteSpace(relId))
            return;

        var vmlRels = XlsxRelationshipReader.LoadTargets(
            archive,
            XlsxPackagePath.GetRelationshipPartPath(vmlPath),
            vmlPath,
            PackageRelNs);
        if (vmlRels.TryGetValue(relId, out var imagePath))
            TryReadImage(archive, imagePath, model);
    }

    private static void TryReadImage(ZipArchive archive, string imagePath, OleObjectModel model)
    {
        var entry = archive.GetEntry(imagePath);
        if (entry is null || entry.Length <= 0 || entry.Length > MaxPreviewBytes)
            return;

        using var stream = entry.Open();
        using var buffer = new MemoryStream((int)entry.Length);
        stream.CopyTo(buffer);
        model.PreviewImageBytes = buffer.ToArray();
        model.PreviewContentType = XlsxPackagePath.GetImageContentType(imagePath);
    }

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
