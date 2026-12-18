using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

public sealed partial class XlsxFileAdapter
{
    /// <summary>Reads a generic package on demand, leaving imported OLE parts in the source workbook.</summary>
    public static bool TryReadOlePackage(Workbook workbook, OleObjectModel item, out byte[]? payload)
    {
        payload = null;
        if (item.IsLinked || !string.Equals(item.ProgId, OlePackagePayloadBuilder.ProgId, StringComparison.OrdinalIgnoreCase))
            return false;
        if (item.EmbeddedPackageBytes is { Length: > 0 } authored)
        {
            payload = authored;
            return true;
        }
        if (item.SourceCapsule?.PayloadBytes is { Length: > 0 } captured)
        {
            payload = captured;
            return true;
        }

        if (!OleSourceLocations.TryGetValue(workbook, out var locations) ||
            !(locations.TryGetValue(item, out var worksheetPath) ||
              item.SourceObjectForClone is { } original && locations.TryGetValue(original, out worksheetPath)) ||
            item.ShapeId is not { } shapeId || !SourcePackages.TryGetValue(workbook, out var package))
            return false;

        try
        {
            using var stream = package.OpenRead();
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            if (archive.GetEntry(worksheetPath) is not { } sheetEntry)
                return false;
            var sheet = XlsxPackageXmlEditor.LoadXml(sheetEntry);
            var container = sheet.Root?.Element(OleSheetNs + "oleObjects");
            if (container is null)
                return false;
            var matches = XlsxFormControlMapper.EnumerateDescendantsThroughAlternateContent(container, OleSheetNs + "oleObject")
                .Where(element => (string?)element.Attribute("shapeId") == shapeId.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .ToArray();
            XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            if (matches.Length != 1 || (string?)matches[0].Attribute(relNs + "id") is not { } id)
                return false;
            var relationship = XlsxOleObjectSourceCapsule.ReadRelationships(archive, worksheetPath).FirstOrDefault(rel => rel.Id == id);
            var path = XlsxOleObjectSourceCapsule.InternalPath(worksheetPath, relationship);
            payload = XlsxOleObjectSourceCapsule.ReadPart(archive, path);
            return payload is { Length: > 0 };
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
