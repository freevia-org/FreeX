using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Reads and updates the print flags on the worksheet and its legacy OLE shape.</summary>
internal sealed class XlsxOleObjectPrint
{
    private static readonly XNamespace SheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace ExcelNs = "urn:schemas-microsoft-com:office:excel";
    private readonly string? _vmlPath;
    private readonly XDocument? _vml;
    private readonly bool _resolved;

    private XlsxOleObjectPrint(string? vmlPath, XDocument? vml, bool resolved)
    {
        _vmlPath = vmlPath;
        _vml = vml;
        _resolved = resolved;
    }

    public static XlsxOleObjectPrint Load(ZipArchive archive, XElement root, Func<string, string?> resolve)
    {
        var marker = root.Element(SheetNs + "legacyDrawing");
        if (marker is null)
            return new(null, null, true);
        var id = (string?)marker.Attribute(RelNs + "id");
        var path = id is null ? null : resolve(id);
        if (path is null || archive.GetEntry(path) is not { } entry)
            return new(null, null, false);
        try { return new(path, XlsxPackageXmlEditor.LoadXml(entry), true); }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException) { return new(null, null, false); }
    }

    public bool Read(XElement oleObject, uint? shapeId)
    {
        // Compatibility representations can disagree. Do not print an object if either
        // representation explicitly disables printing.
        var modern = oleObject.Elements(SheetNs + "objectPr")
            .Select(element => (string?)element.Attribute("print"));
        var legacy = shapeId is { } id && _vml is not null &&
                     XlsxOleVmlIdentity.TryFind(_vml, id, out var shape) && shape is not null
            ? shape.Elements(ExcelNs + "ClientData").Elements(ExcelNs + "PrintObject").Select(element => element.Value)
            : [];
        return !modern.Concat(legacy).Any(value => TryRead(value, out var flag) && !flag);
    }

    public static void Save(ZipArchive archive, string worksheetPath, XElement root, XDocument rels, OleObjectModel item)
    {
        if (item.ShapeId is not { } id)
            throw new InvalidDataException("The OLE print target has no shape ID.");
        var idText = id.ToString(CultureInfo.InvariantCulture);
        var oleObjects = root.Element(SheetNs + "oleObjects");
        var matches = oleObjects is null ? [] : XlsxFormControlMapper
            .EnumerateDescendantsThroughAlternateContent(oleObjects, SheetNs + "oleObject")
            .Where(element => (string?)element.Attribute("shapeId") == idText).ToArray();
        if (matches.Length != 1)
            throw new InvalidDataException("The OLE print target is missing or ambiguous.");
        var properties = matches[0].Elements(SheetNs + "objectPr").ToArray();
        var sources = Load(archive, root, relationshipId =>
        {
            var relationship = rels.Root?.Elements(PackageRelNs + "Relationship")
                .SingleOrDefault(element => (string?)element.Attribute("Id") == relationshipId);
            var target = (string?)relationship?.Attribute("Target");
            return target is null || (string?)relationship?.Attribute("TargetMode") == "External"
                ? null : XlsxPackagePath.ResolveRelationshipTarget(worksheetPath, target);
        });
        if (!sources._resolved)
            throw new InvalidDataException("The OLE VML print representation could not be resolved.");
        XElement? shape = null;
        if (sources._vml is not null &&
            (!XlsxOleVmlIdentity.TryFind(sources._vml, id, out shape) ||
             shape?.Ancestors(XName.Get("group", "urn:schemas-microsoft-com:vml")).Any() == true))
            throw new InvalidDataException("The OLE VML print target is ambiguous or grouped.");
        var clientData = shape?.Elements(ExcelNs + "ClientData").ToArray() ?? [];
        if (properties.Length > 1 || clientData.Length > 1 ||
            shape is not null && clientData.Length != 1 ||
            clientData.Any(element => element.Elements(ExcelNs + "PrintObject").Count() > 1) ||
            properties.Length == 0 && clientData.Length == 0)
            throw new InvalidDataException("The OLE print representation cannot safely be changed.");
        if (properties.Any(element => element.Attribute("print") is { } attr && !TryRead(attr.Value, out _)) ||
            clientData.Any(element => element.Element(ExcelNs + "PrintObject") is { } flag && !TryRead(flag.Value, out _)))
            throw new InvalidDataException("The OLE print flag is not recognized.");

        foreach (var property in properties)
            property.SetAttributeValue("print", item.PrintObject ? null : "0");
        if (clientData.Length == 1 && sources._vmlPath is { } vmlPath && sources._vml is { } vml)
        {
            var markerId = (string)root.Element(SheetNs + "legacyDrawing")!.Attribute(RelNs + "id")!;
            var privatePath = XlsxWorksheetOleObjectWriter.EnsurePrivateVmlPart(archive, worksheetPath, rels, markerId, vmlPath);
            var flag = clientData[0].Element(ExcelNs + "PrintObject");
            if (flag is null)
                clientData[0].Add(new XElement(ExcelNs + "PrintObject", item.PrintObject ? "True" : "False"));
            else
                flag.Value = item.PrintObject ? "True" : "False";
            XlsxPackageXmlEditor.ReplaceXml(archive, privatePath, vml);
        }
    }

    private static bool TryRead(string? value, out bool flag)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "1": case "true": case "t": case "": flag = true; return true;
            case "0": case "false": case "f": flag = false; return true;
            default: flag = true; return false;
        }
    }
}
