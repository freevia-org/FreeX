using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace FreeX.Core.IO;

/// <summary>
/// Excel refuses to open a workbook with a cell whose cached error is one of the newer error codes
/// (#SPILL!, #CALC!, #FIELD!, #CONNECT!, #BLOCKED!, #UNKNOWN!, #BUSY!) written as a plain
/// <c>&lt;v&gt;</c>, even with Open and Repair. Excel itself stores such a cell as <c>#VALUE!</c>
/// with a <c>vm</c> index into the workbook's value metadata, which points at a rich value of
/// structure <c>_error</c> holding the real error type. This last save pass rewrites every such
/// cell that way, adding to the metadata and rich value parts already in the package or creating
/// them.
/// </summary>
internal static class XlsxRichErrorValueWriter
{
    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RichDataNs = "http://schemas.microsoft.com/office/spreadsheetml/2017/richdata";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    private const string WorkbookPart = "xl/workbook.xml";
    private const string WorkbookRelsPart = "xl/_rels/workbook.xml.rels";
    private const string MetadataRelType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sheetMetadata";
    private const string RichValueRelType = "http://schemas.microsoft.com/office/2017/06/relationships/rdRichValue";
    private const string RichValueStructureRelType = "http://schemas.microsoft.com/office/2017/06/relationships/rdRichValueStructure";
    private const string RichValueFutureMetadataUri = "{3e2802c4-a4d2-4d8b-9148-e3be6c30e623}";
    private const string ErrorStructureType = "_error";

    // The errorType Excel writes in an _error rich value for each code.
    private static readonly IReadOnlyDictionary<string, int> ErrorTypes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["#SPILL!"] = 8,
        ["#CONNECT!"] = 9,
        ["#BLOCKED!"] = 10,
        ["#UNKNOWN!"] = 11,
        ["#FIELD!"] = 12,
        ["#CALC!"] = 13,
        ["#BUSY!"] = 14,
    };

    public static bool IsRichErrorCode(string? code) => code is not null && ErrorTypes.ContainsKey(code);

    public static void Save(Stream packageStream)
    {
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);
        var paths = XlsxWorkbookWorksheetPathMap.TryCreate(archive);
        if (paths is null)
            return;

        var worksheets = new List<(string Path, XDocument Xml, List<(XElement Cell, int ErrorType)> Cells)>();
        foreach (var worksheet in paths.Worksheets)
        {
            var entry = archive.GetEntry(worksheet.WorksheetPath);
            if (entry is null)
                continue;
            var xml = XlsxPackageXmlEditor.LoadXml(entry);
            var cells = new List<(XElement, int)>();
            foreach (var cell in xml.Root?.Element(MainNs + "sheetData")?.Elements(MainNs + "row").Elements(MainNs + "c") ?? [])
            {
                if ((string?)cell.Attribute("t") != "e" || cell.Attribute("vm") is not null)
                    continue;
                if (ErrorTypes.TryGetValue(cell.Element(MainNs + "v")?.Value.Trim() ?? "", out var errorType))
                    cells.Add((cell, errorType));
            }
            if (cells.Count > 0)
                worksheets.Add((worksheet.WorksheetPath, xml, cells));
        }

        if (worksheets.Count == 0)
            return;

        var workbookRels = XlsxPackageXmlEditor.LoadXml(archive.GetEntry(WorkbookRelsPart)!);
        var metadataPath = EnsurePart(archive, workbookRels, MetadataRelType, "xl/metadata.xml",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheetMetadata+xml",
            () => new XDocument(new XElement(MainNs + "metadata")));
        var richValuePath = EnsurePart(archive, workbookRels, RichValueRelType, "xl/richData/rdrichvalue.xml",
            "application/vnd.ms-excel.rdrichvalue+xml",
            () => new XDocument(new XElement(RichDataNs + "rvData", new XAttribute("count", 0))));
        var structurePath = EnsurePart(archive, workbookRels, RichValueStructureRelType, "xl/richData/rdrichvaluestructure.xml",
            "application/vnd.ms-excel.rdrichvaluestructure+xml",
            () => new XDocument(new XElement(RichDataNs + "rvStructures", new XAttribute("count", 0))));
        XlsxPackageXmlEditor.ReplaceXml(archive, WorkbookRelsPart, workbookRels);

        var metadata = XlsxPackageXmlEditor.LoadXml(archive.GetEntry(metadataPath)!);
        var richValues = XlsxPackageXmlEditor.LoadXml(archive.GetEntry(richValuePath)!);
        var structures = XlsxPackageXmlEditor.LoadXml(archive.GetEntry(structurePath)!);

        var structureIndex = EnsureErrorStructure(structures.Root!);
        var metadataTypeIndex = EnsureRichValueMetadataType(metadata.Root!);
        var futureMetadata = EnsureFutureMetadata(metadata.Root!);
        var valueMetadata = EnsureValueMetadata(metadata.Root!);

        // Reuse a rich value already bound to that error, so repeated saves do not grow the parts.
        var valueMetadataByErrorType = new Dictionary<int, int>();
        foreach (var (existingVm, code) in ReadErrorCodesByValueMetadata(metadata.Root, richValues.Root, structures.Root))
            valueMetadataByErrorType.TryAdd(ErrorTypes[code], existingVm);
        foreach (var (path, xml, cells) in worksheets)
        {
            foreach (var (cell, errorType) in cells)
            {
                if (!valueMetadataByErrorType.TryGetValue(errorType, out var vm))
                {
                    var richValueIndex = richValues.Root!.Elements(RichDataNs + "rv").Count();
                    richValues.Root.Add(new XElement(RichDataNs + "rv",
                        new XAttribute("s", structureIndex),
                        new XElement(RichDataNs + "v", errorType.ToString(CultureInfo.InvariantCulture))));

                    var futureIndex = futureMetadata.Elements(MainNs + "bk").Count();
                    futureMetadata.Add(new XElement(MainNs + "bk",
                        new XElement(MainNs + "extLst",
                            new XElement(MainNs + "ext",
                                new XAttribute("uri", RichValueFutureMetadataUri),
                                new XElement(RichDataNs + "rvb", new XAttribute("i", richValueIndex))))));

                    valueMetadata.Add(new XElement(MainNs + "bk",
                        new XElement(MainNs + "rc",
                            new XAttribute("t", metadataTypeIndex),
                            new XAttribute("v", futureIndex))));
                    vm = valueMetadata.Elements(MainNs + "bk").Count();
                    valueMetadataByErrorType[errorType] = vm;
                }

                cell.SetAttributeValue("vm", vm);
                cell.Element(MainNs + "v")!.Value = "#VALUE!";
            }
            XlsxPackageXmlEditor.ReplaceXml(archive, path, xml);
        }

        SetCount(richValues.Root!, RichDataNs + "rv");
        SetCount(futureMetadata, MainNs + "bk");
        SetCount(valueMetadata, MainNs + "bk");
        if (metadata.Root!.GetPrefixOfNamespace(RichDataNs) is null)
            metadata.Root.SetAttributeValue(XNamespace.Xmlns + "xlrd", RichDataNs.NamespaceName);

        XlsxPackageXmlEditor.ReplaceXml(archive, metadataPath, metadata);
        XlsxPackageXmlEditor.ReplaceXml(archive, richValuePath, richValues);
        XlsxPackageXmlEditor.ReplaceXml(archive, structurePath, structures);
    }

    /// <summary>
    /// The load side: a cell Excel stored as <c>#VALUE!</c> bound to an <c>_error</c> rich value
    /// gets its real error back (#SPILL!, #CALC!, ...).
    /// </summary>
    public static void Load(Stream packageStream, FreeX.Core.Model.Workbook workbook)
    {
        packageStream.Position = 0;
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Read, leaveOpen: true);
        var workbookRelsEntry = archive.GetEntry(WorkbookRelsPart);
        if (workbookRelsEntry is null)
            return;
        var workbookRels = XlsxPackageXmlEditor.LoadXml(workbookRelsEntry);
        if (FindPart(archive, workbookRels, MetadataRelType) is not { } metadataEntry ||
            FindPart(archive, workbookRels, RichValueRelType) is not { } richValueEntry ||
            FindPart(archive, workbookRels, RichValueStructureRelType) is not { } structureEntry)
            return;

        var codesByVm = ReadErrorCodesByValueMetadata(
            XlsxPackageXmlEditor.LoadXml(metadataEntry).Root,
            XlsxPackageXmlEditor.LoadXml(richValueEntry).Root,
            XlsxPackageXmlEditor.LoadXml(structureEntry).Root);
        if (codesByVm.Count == 0)
            return;

        var paths = XlsxWorkbookWorksheetPathMap.TryCreate(archive);
        if (paths is null)
            return;
        foreach (var sheet in workbook.Sheets)
        {
            if (!paths.SheetPathsByName.TryGetValue(sheet.Name, out var path) || archive.GetEntry(path) is not { } entry)
                continue;
            var xml = XlsxPackageXmlEditor.LoadXml(entry);
            foreach (var cell in xml.Root?.Element(MainNs + "sheetData")?.Elements(MainNs + "row").Elements(MainNs + "c") ?? [])
            {
                if ((string?)cell.Attribute("t") != "e" ||
                    !int.TryParse((string?)cell.Attribute("vm"), NumberStyles.None, CultureInfo.InvariantCulture, out var vm) ||
                    !codesByVm.TryGetValue(vm, out var code) ||
                    !FreeX.Core.Model.CellAddress.TryParse((string?)cell.Attribute("r") ?? "", sheet.Id, out var address) ||
                    sheet.GetCell(address) is not { Value: FreeX.Core.Model.ErrorValue } modelCell)
                    continue;
                modelCell.Value = new FreeX.Core.Model.ErrorValue(code);
            }
        }
    }

    // vm is a 1-based index into valueMetadata; each bk's rc names a metadata type (1-based) and a
    // futureMetadata bk whose rvb names the rich value.
    private static Dictionary<int, string> ReadErrorCodesByValueMetadata(XElement? metadata, XElement? richValues, XElement? structures)
    {
        var result = new Dictionary<int, string>();
        if (metadata is null || richValues is null || structures is null)
            return result;

        var types = metadata.Element(MainNs + "metadataTypes")?.Elements(MainNs + "metadataType").ToList() ?? [];
        var future = metadata.Elements(MainNs + "futureMetadata")
            .FirstOrDefault(element => (string?)element.Attribute("name") == "XLRICHVALUE")?.Elements(MainNs + "bk").ToList();
        if (future is null)
            return result;
        var structureList = structures.Elements(RichDataNs + "s").ToList();
        var valueList = richValues.Elements(RichDataNs + "rv").ToList();
        var codesByErrorType = ErrorTypes.ToDictionary(pair => pair.Value, pair => pair.Key);

        var vm = 0;
        foreach (var bk in metadata.Element(MainNs + "valueMetadata")?.Elements(MainNs + "bk") ?? [])
        {
            vm++;
            var rc = bk.Element(MainNs + "rc");
            if (!TryIndex(rc?.Attribute("t"), out var typeIndex) || typeIndex < 1 || typeIndex > types.Count ||
                (string?)types[typeIndex - 1].Attribute("name") != "XLRICHVALUE" ||
                !TryIndex(rc?.Attribute("v"), out var futureIndex) || futureIndex >= future.Count ||
                !TryIndex(future[futureIndex].Descendants(RichDataNs + "rvb").FirstOrDefault()?.Attribute("i"), out var valueIndex) ||
                valueIndex >= valueList.Count ||
                !TryIndex(valueList[valueIndex].Attribute("s"), out var structureIndex) || structureIndex >= structureList.Count ||
                (string?)structureList[structureIndex].Attribute("t") != ErrorStructureType)
                continue;

            var keys = structureList[structureIndex].Elements(RichDataNs + "k").Select(key => (string?)key.Attribute("n")).ToList();
            var values = valueList[valueIndex].Elements(RichDataNs + "v").ToList();
            var errorTypeKey = keys.FindIndex(key => string.Equals(key, "errorType", StringComparison.Ordinal));
            if (errorTypeKey >= 0 && errorTypeKey < values.Count &&
                int.TryParse(values[errorTypeKey].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var errorType) &&
                codesByErrorType.TryGetValue(errorType, out var code))
                result[vm] = code;
        }

        return result;

        static bool TryIndex(XAttribute? attribute, out int index) =>
            int.TryParse((string?)attribute, NumberStyles.None, CultureInfo.InvariantCulture, out index);
    }

    private static ZipArchiveEntry? FindPart(ZipArchive archive, XDocument workbookRels, string relationshipType)
    {
        foreach (var relationship in workbookRels.Root?.Elements(PackageRelNs + "Relationship") ?? [])
        {
            if ((string?)relationship.Attribute("Type") != relationshipType ||
                (string?)relationship.Attribute("TargetMode") == "External")
                continue;
            var target = XlsxPackagePath.ResolveRelationshipTarget(WorkbookPart, (string?)relationship.Attribute("Target") ?? "");
            if (archive.GetEntry(target) is { } entry)
                return entry;
        }
        return null;
    }

    private static string EnsurePart(
        ZipArchive archive,
        XDocument workbookRels,
        string relationshipType,
        string defaultPath,
        string contentType,
        Func<XDocument> create)
    {
        foreach (var relationship in workbookRels.Root?.Elements(PackageRelNs + "Relationship") ?? [])
        {
            if ((string?)relationship.Attribute("Type") != relationshipType ||
                (string?)relationship.Attribute("TargetMode") == "External")
                continue;
            var target = XlsxPackagePath.ResolveRelationshipTarget(WorkbookPart, (string?)relationship.Attribute("Target") ?? "");
            if (archive.GetEntry(target) is not null)
                return target;
        }

        XlsxPackageXmlEditor.ReplaceXml(archive, defaultPath, create());
        XlsxPackageXmlEditor.EnsureSpecificContentType(archive, "/" + defaultPath, contentType);
        XlsxPackageXmlEditor.EnsureRelationshipForPackagePart(workbookRels, PackageRelNs, WorkbookPart, defaultPath, relationshipType);
        return defaultPath;
    }

    private static int EnsureErrorStructure(XElement structures)
    {
        var index = 0;
        foreach (var structure in structures.Elements(RichDataNs + "s"))
        {
            var keys = structure.Elements(RichDataNs + "k").Select(key => (string?)key.Attribute("n")).ToList();
            if ((string?)structure.Attribute("t") == ErrorStructureType && keys.Count == 1 && keys[0] == "errorType")
                return index;
            index++;
        }

        structures.Add(new XElement(RichDataNs + "s",
            new XAttribute("t", ErrorStructureType),
            new XElement(RichDataNs + "k", new XAttribute("n", "errorType"), new XAttribute("t", "i"))));
        SetCount(structures, RichDataNs + "s");
        return index;
    }

    // The 1-based index of the XLRICHVALUE metadata type, added if missing.
    private static int EnsureRichValueMetadataType(XElement metadata)
    {
        var types = metadata.Element(MainNs + "metadataTypes");
        if (types is null)
        {
            types = new XElement(MainNs + "metadataTypes");
            metadata.AddFirst(types);
        }

        var index = 1;
        foreach (var type in types.Elements(MainNs + "metadataType"))
        {
            if ((string?)type.Attribute("name") == "XLRICHVALUE")
                return index;
            index++;
        }

        types.Add(new XElement(MainNs + "metadataType",
            new XAttribute("name", "XLRICHVALUE"),
            new XAttribute("minSupportedVersion", 120000),
            new XAttribute("copy", 1),
            new XAttribute("pasteAll", 1),
            new XAttribute("pasteValues", 1),
            new XAttribute("merge", 1),
            new XAttribute("splitFirst", 1),
            new XAttribute("rowColShift", 1),
            new XAttribute("clearFormats", 1),
            new XAttribute("clearComments", 1),
            new XAttribute("assign", 1),
            new XAttribute("coerce", 1)));
        SetCount(types, MainNs + "metadataType");
        return index;
    }

    // CT_Metadata order: metadataTypes, metadataStrings, mdxMetadata, futureMetadata*, cellMetadata,
    // valueMetadata, extLst.
    private static XElement EnsureFutureMetadata(XElement metadata)
    {
        var existing = metadata.Elements(MainNs + "futureMetadata")
            .FirstOrDefault(element => (string?)element.Attribute("name") == "XLRICHVALUE");
        if (existing is not null)
            return existing;

        var future = new XElement(MainNs + "futureMetadata", new XAttribute("name", "XLRICHVALUE"));
        var before = metadata.Elements().FirstOrDefault(element =>
            element.Name == MainNs + "cellMetadata" || element.Name == MainNs + "valueMetadata" || element.Name == MainNs + "extLst");
        if (before is null)
            metadata.Add(future);
        else
            before.AddBeforeSelf(future);
        return future;
    }

    private static XElement EnsureValueMetadata(XElement metadata)
    {
        var existing = metadata.Element(MainNs + "valueMetadata");
        if (existing is not null)
            return existing;

        var valueMetadata = new XElement(MainNs + "valueMetadata");
        var extLst = metadata.Element(MainNs + "extLst");
        if (extLst is null)
            metadata.Add(valueMetadata);
        else
            extLst.AddBeforeSelf(valueMetadata);
        return valueMetadata;
    }

    private static void SetCount(XElement element, XName childName) =>
        element.SetAttributeValue("count", element.Elements(childName).Count());
}
