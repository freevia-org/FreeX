using Free.Shared.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// Turns an Excel Binary Workbook (.xlsb) package into the equivalent macro-enabled Office Open XML
/// package (.xlsm layout), so the regular .xlsx loader can read it. The BIFF12 workbook, worksheet,
/// styles, shared string and comment parts are decoded to SpreadsheetML; every other part (themes,
/// drawings, charts, pictures, VML, the VBA project...) is shared by both formats and copied as is.
/// Binary parts that are not decoded yet are left out with a warning.
/// </summary>
internal static class XlsbPackageReader
{
    public const string WorkbookContentType = "application/vnd.ms-excel.sheet.macroEnabled.main+xml";
    private const string WorksheetContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";
    private const string StylesContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml";
    private const string SharedStringsContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml";
    private const string CommentsContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.comments+xml";
    private const string RelTypeBase = XlsbPackageWriter.RelTypeBase;

    public static IReadOnlyList<string> Convert(Stream xlsbPackage, Stream destination)
    {
        var warnings = new XlsbWarnings();
        using var input = new ZipArchive(xlsbPackage, ZipArchiveMode.Read, leaveOpen: true);
        var package = new OpcPackage(input);

        var workbookPath = package.GetRelationships(string.Empty)
            .FirstOrDefault(r => r.Type == XlsbPackageWriter.OfficeDocumentRelType)?.TargetPath
            ?? throw new InvalidDataException("The package has no main workbook part.");
        if (!string.Equals(package.GetContentType(workbookPath), XlsbPackageWriter.WorkbookContentType, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The package is not an Excel Binary Workbook.");
        var workbookRels = package.GetRelationships(workbookPath);

        var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var converted = new Dictionary<string, (byte[] Bytes, string ContentType)>(StringComparer.OrdinalIgnoreCase);
        var dropped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var newWorkbookPath = XlsbPackageWriter.ChangeExtension(workbookPath, ".xml");
        renamed[workbookPath] = newWorkbookPath;

        // Styles first: shared strings and comments refer to its fonts.
        var styles = new XlsbStylesReader();
        var stylesRel = workbookRels.FirstOrDefault(r => r.Type == RelTypeBase + "styles");
        var stylesXml = styles.Read(stylesRel is null ? [] : package.ReadBytes(stylesRel.TargetPath));
        var stylesPath = stylesRel is null
            ? XlsbPackageWriter.DirectoryOf(newWorkbookPath) + "styles.xml"
            : XlsbPackageWriter.ChangeExtension(stylesRel.TargetPath, ".xml");
        if (stylesRel is not null)
            renamed[stylesRel.TargetPath] = stylesPath;
        converted[stylesPath] = (Serialize(stylesXml), StylesContentType);

        var sstRel = workbookRels.FirstOrDefault(r => r.Type == RelTypeBase + "sharedStrings");
        if (sstRel is not null)
        {
            var path = XlsbPackageWriter.ChangeExtension(sstRel.TargetPath, ".xml");
            renamed[sstRel.TargetPath] = path;
            converted[path] = (Serialize(XlsbSharedPartsReader.ReadSharedStrings(package.ReadBytes(sstRel.TargetPath), styles)), SharedStringsContentType);
        }

        // Linked workbooks: names and formulas in the workbook part already refer to them.
        var externalParts = new Dictionary<string, string>(StringComparer.Ordinal);
        var workbookReader = new XlsbWorkbookPartReader(warnings, relId =>
        {
            var rel = workbookRels.FirstOrDefault(r => r.Id == relId && !r.IsExternal && r.Type == RelTypeBase + "externalLink");
            if (rel is null || !package.Exists(rel.TargetPath))
                return null;
            try
            {
                var book = XlsbExternalLinkPart.Read(package.ReadBytes(rel.TargetPath));
                if (book is not null)
                    externalParts[relId] = rel.TargetPath;
                return book;
            }
            catch (InvalidDataException)
            {
                // A damaged link part is left out like one this reader does not decode.
                return null;
            }
        });
        var workbookXml = workbookReader.Read(package.ReadBytes(workbookPath));
        foreach (var (relId, book) in workbookReader.ExternalBooks)
        {
            var path = XlsbPackageWriter.ChangeExtension(externalParts[relId], ".xml");
            renamed[externalParts[relId]] = path;
            converted[path] = (Serialize(book.Xml), XlsbExternalBook.XmlContentType);
        }
        var formulas = workbookReader.Formulas;

        // PivotCaches, then the PivotTables on each sheet. One that cannot be read is left out with a warning.
        var keptCacheParts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pivotCaches = workbookXml.Root!.Element(M("pivotCaches"));
        foreach (var (cacheId, relId) in workbookReader.PivotCaches)
        {
            var rel = workbookRels.FirstOrDefault(r => r.Id == relId && !r.IsExternal);
            if (rel is null || !package.Exists(rel.TargetPath))
                continue;
            var recordsRel = package.GetRelationships(rel.TargetPath).FirstOrDefault(r => r.Type == RelTypeBase + "pivotCacheRecords" && !r.IsExternal);
            try
            {
                var definition = XlsbPivotCachePart.ReadDefinition(package.ReadBytes(rel.TargetPath), out var recordsRelId);
                if (recordsRel is not null && recordsRel.Id == recordsRelId && package.Exists(recordsRel.TargetPath))
                {
                    var records = XlsbPivotCachePart.ReadRecords(package.ReadBytes(recordsRel.TargetPath), definition.Root!);
                    var recordsPath = XlsbPackageWriter.ChangeExtension(recordsRel.TargetPath, ".xml");
                    renamed[recordsRel.TargetPath] = recordsPath;
                    converted[recordsPath] = (Serialize(records), XlsbPivotCachePart.RecordsXmlContentType);
                }
                else if (recordsRel is not null)
                {
                    dropped.Add(recordsRel.TargetPath);
                }
                var path = XlsbPackageWriter.ChangeExtension(rel.TargetPath, ".xml");
                renamed[rel.TargetPath] = path;
                converted[path] = (Serialize(definition), XlsbPivotCachePart.DefinitionXmlContentType);
                keptCacheParts.Add(rel.TargetPath);
            }
            catch (Exception ex) when (ex is XlsbPivotNotSupportedException or InvalidDataException or ArgumentException or IndexOutOfRangeException or FormatException)
            {
                warnings.Add($"[xlsb]: A PivotTable data cache could not be read from the .xlsb file ({ex.Message}), so the PivotTables that use it were left out.");
                renamed.Remove(rel.TargetPath);
                dropped.Add(rel.TargetPath);
                if (recordsRel is not null)
                {
                    renamed.Remove(recordsRel.TargetPath);
                    dropped.Add(recordsRel.TargetPath);
                }
                pivotCaches?.Elements(M("pivotCache")).Where(c => c.Attribute(Rel + "id")?.Value == relId).Remove();
            }
        }
        if (pivotCaches is not null && !pivotCaches.HasElements)
            pivotCaches.Remove();
        for (var i = 0; i < workbookReader.Sheets.Count; i++)
        {
            var sheetRel = workbookRels.FirstOrDefault(r => r.Id == workbookReader.Sheets[i].RelId);
            if (sheetRel is null || !package.Exists(sheetRel.TargetPath))
                continue;
            foreach (var pivotRel in package.GetRelationships(sheetRel.TargetPath).Where(r => r.Type == RelTypeBase + "pivotTable" && !r.IsExternal && package.Exists(r.TargetPath)))
            {
                var cacheRel = package.GetRelationships(pivotRel.TargetPath).FirstOrDefault(r => r.Type == RelTypeBase + "pivotCacheDefinition" && !r.IsExternal);
                if (cacheRel is null || !keptCacheParts.Contains(cacheRel.TargetPath))
                {
                    dropped.Add(pivotRel.TargetPath);
                    continue;
                }
                try
                {
                    var pivot = XlsbPivotTablePart.Read(package.ReadBytes(pivotRel.TargetPath));
                    var path = XlsbPackageWriter.ChangeExtension(pivotRel.TargetPath, ".xml");
                    renamed[pivotRel.TargetPath] = path;
                    converted[path] = (Serialize(pivot), XlsbPivotTablePart.XmlContentType);
                }
                catch (Exception ex) when (ex is XlsbPivotNotSupportedException or InvalidDataException or ArgumentException or IndexOutOfRangeException or FormatException)
                {
                    warnings.Add($"[xlsb]: A PivotTable on sheet \"{workbookReader.Sheets[i].Name}\" could not be read from the .xlsb file ({ex.Message}), so it was left out.");
                    dropped.Add(pivotRel.TargetPath);
                }
            }
        }

        // Cell metadata: Excel marks each dynamic-array formula (one that spills, or a LAMBDA or
        // other formula that fills one cell) with it. Kept as the XML part the .xlsx reader knows,
        // so those formulas stay dynamic instead of becoming Ctrl+Shift+Enter arrays.
        // Value metadata points a cell at a rich value: the real error of a cell cached as #VALUE!
        // (#SPILL!), or a picture in the cell. A part with only those types is kept whole.
        IReadOnlySet<int> dynamicArrayMetadata = new HashSet<int>();
        var keepsAllMetadata = false;
        foreach (var path in package.PartPaths)
        {
            if (renamed.ContainsKey(path) || dropped.Contains(path) ||
                package.GetContentType(path)?.Contains("sheetmetadata", StringComparison.OrdinalIgnoreCase) != true)
                continue;
            var bytes = package.ReadBytes(path);
            var newPath = XlsbPackageWriter.ChangeExtension(path, ".xml");
            if (XlsbCellMetadata.ToXml(bytes) is { } whole)
            {
                keepsAllMetadata = true;
                renamed[path] = newPath;
                converted[newPath] = (Encoding.UTF8.GetBytes(whole.Declaration + whole.ToString(SaveOptions.DisableFormatting)), XlsbCellMetadata.XmlContentType);
                break;
            }

            warnings.Add("[xlsb]: Pictures in cells, linked data types and other cell metadata are not read from .xlsb files yet, so they were left out.");
            dynamicArrayMetadata = XlsbCellMetadata.DynamicArrayIndexes(bytes);
            if (dynamicArrayMetadata.Count == 0)
                continue;
            renamed[path] = newPath;
            converted[newPath] = (Encoding.UTF8.GetBytes(XlsbCellMetadata.DynamicArrayXml), XlsbCellMetadata.XmlContentType);
            break;
        }

        // Binary parts this reader does not decode.
        foreach (var path in package.PartPaths)
        {
            if (renamed.ContainsKey(path) || dropped.Contains(path))
                continue;
            if (IsUndecodedPart(package.GetContentType(path), out var description))
            {
                dropped.Add(path);
                if (description is not null)
                    warnings.Add($"[xlsb]: {description} are not read from .xlsb files yet, so they were left out.");
            }
        }

        // Tables first: formulas anywhere in the workbook can refer to them.
        var tableParts = new Dictionary<string, XlsbTableInfo>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < workbookReader.Sheets.Count; i++)
        {
            var sheetRel = workbookRels.FirstOrDefault(r => r.Id == workbookReader.Sheets[i].RelId);
            if (sheetRel is null || !package.Exists(sheetRel.TargetPath))
                continue;
            foreach (var tableRel in package.GetRelationships(sheetRel.TargetPath).Where(r => r.Type == RelTypeBase + "table" && !r.IsExternal && package.Exists(r.TargetPath)))
            {
                if (XlsbTablePart.Describe(package.ReadBytes(tableRel.TargetPath), i) is not { } info)
                    continue;
                info.IsNative = true;
                formulas.Tables.Add(info);
                tableParts[tableRel.TargetPath] = info;
            }
        }

        // Worksheets and their comments.
        var keptSheets = new List<int>();
        for (var i = 0; i < workbookReader.Sheets.Count; i++)
        {
            var (relId, name) = workbookReader.Sheets[i];
            var rel = workbookRels.FirstOrDefault(r => r.Id == relId);
            if (rel is not null && rel.Type.EndsWith("/chartsheet", StringComparison.Ordinal) && package.Exists(rel.TargetPath))
            {
                keptSheets.Add(i);
                var chartsheetPath = XlsbPackageWriter.ChangeExtension(rel.TargetPath, ".xml");
                renamed[rel.TargetPath] = chartsheetPath;
                converted[chartsheetPath] = (Serialize(XlsbChartsheetPart.Read(package.ReadBytes(rel.TargetPath), warnings, name)), XlsbChartsheetPart.XmlContentType);
                continue;
            }
            // An Excel 4.0 macro sheet has a worksheet's records; it becomes the macro sheet part an
            // .xlsm file has, which FreeX keeps as .xlsx saves do (XlsxUnsupportedSheetReferencePreserver).
            var isMacroSheet = rel is not null && IsMacroSheetRelationship(rel.Type);
            if (rel is null || !(isMacroSheet || rel.Type.EndsWith("/worksheet", StringComparison.Ordinal)) || !package.Exists(rel.TargetPath))
            {
                warnings.Add($"[xlsb]: The sheet \"{name}\" is a dialog sheet, which FreeX does not read from .xlsb files yet, so it was left out.");
                if (rel is not null)
                    dropped.Add(rel.TargetPath);
                continue;
            }
            keptSheets.Add(i);

            var sheetXml = new XlsbWorksheetReader(package.ReadBytes(rel.TargetPath), i, name, formulas, styles, warnings)
            {
                DynamicArrayMetadata = dynamicArrayMetadata,
                KeepsAllMetadata = keepsAllMetadata,
            }.Read();
            var sheetRels = package.GetRelationships(rel.TargetPath);
            var droppedIds = sheetRels.Where(r => !r.IsExternal && dropped.Contains(r.TargetPath)).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
            if (droppedIds.Count > 0)
                RemoveDroppedReferences(sheetXml, droppedIds);

            var newPath = XlsbPackageWriter.ChangeExtension(rel.TargetPath, ".xml");
            renamed[rel.TargetPath] = newPath;
            if (isMacroSheet && sheetXml.Root is { } macroRoot)
            {
                macroRoot.Name = XlsbPackageWriter.MacroSheetNs + "macrosheet";
                macroRoot.SetAttributeValue(XNamespace.Xmlns + "xm", XlsbPackageWriter.MacroSheetNs.NamespaceName);
                var intl = package.GetContentType(rel.TargetPath)?.Contains("intlmacrosheet", StringComparison.OrdinalIgnoreCase) == true;
                converted[newPath] = (Serialize(sheetXml), (intl ? XlsbPackageWriter.IntlMacroSheetContentType : XlsbPackageWriter.MacroSheetContentType) + "+xml");
                continue;
            }
            converted[newPath] = (Serialize(sheetXml), WorksheetContentType);

            foreach (var tableRel in sheetRels.Where(r => tableParts.ContainsKey(r.TargetPath)))
            {
                var tablePath = XlsbPackageWriter.ChangeExtension(tableRel.TargetPath, ".xml");
                renamed[tableRel.TargetPath] = tablePath;
                converted[tablePath] = (Serialize(XlsbTablePart.Read(package.ReadBytes(tableRel.TargetPath), tableParts[tableRel.TargetPath], formulas, warnings)), XlsbTablePart.XmlContentType);
            }

            foreach (var commentRel in sheetRels.Where(r => r.Type == RelTypeBase + "comments" && !r.IsExternal && package.Exists(r.TargetPath)))
            {
                var commentPath = XlsbPackageWriter.ChangeExtension(commentRel.TargetPath, ".xml");
                renamed[commentRel.TargetPath] = commentPath;
                converted[commentPath] = (Serialize(XlsbSharedPartsReader.ReadComments(package.ReadBytes(commentRel.TargetPath), styles)), CommentsContentType);
            }
        }
        if (keptSheets.All(i => workbookRels.FirstOrDefault(r => r.Id == workbookReader.Sheets[i].RelId)?.Type.EndsWith("/chartsheet", StringComparison.Ordinal) == true))
            throw new InvalidDataException("The workbook has no worksheets FreeX can read.");

        RemoveDroppedSheets(workbookXml, keptSheets, workbookReader.Sheets.Count);
        converted[newWorkbookPath] = (Serialize(workbookXml), WorkbookContentType);

        XlsbPackageWriter.WritePackage(package, destination, renamed, converted, dropped, workbookPath,
            addStylesRelationship: stylesRel is null, addSharedStringsRelationship: false, addedPartExtension: ".xml");
        return warnings.Items;
    }

    internal static bool IsMacroSheetRelationship(string type) =>
        type.EndsWith("/xlMacrosheet", StringComparison.Ordinal) || type.EndsWith("/xlIntlMacrosheet", StringComparison.Ordinal);

    private static bool IsUndecodedPart(string? contentType, out string? description)
    {
        description = null;
        if (contentType is null)
            return false;
        var type = contentType.ToLowerInvariant();
        if (type.Contains("slicer", StringComparison.Ordinal) || type.Contains("timeline", StringComparison.Ordinal))
        {
            description = "Slicers and timelines";
            return true;
        }
        if (!type.StartsWith("application/vnd.ms-excel.", StringComparison.Ordinal) || type.EndsWith("+xml", StringComparison.Ordinal))
            return false;
        // Decoded parts (sheets are handled one by one, as their relationship type decides).
        if (type is "application/vnd.ms-excel.worksheet" or XlsbPackageWriter.MacroSheetContentType or XlsbPackageWriter.IntlMacroSheetContentType
            or XlsbChartsheetPart.ContentType or "application/vnd.ms-excel.comments" or XlsbTablePart.ContentType
            or "application/vnd.ms-excel.sharedstrings" or "application/vnd.ms-excel.styles")
            return false;
        description = type switch
        {
            var t when t.Contains("calcchain", StringComparison.Ordinal) => null, // Excel rebuilds it
            // A list of the cells with volatile functions such as NOW or RAND, which Excel also rebuilds.
            var t when t.Contains("volatiledependencies", StringComparison.Ordinal) => null,
            var t when t.Contains("sheetmetadata", StringComparison.Ordinal) || t.Contains("binindex", StringComparison.Ordinal) => null,
            var t when t.EndsWith(".chartsheet", StringComparison.Ordinal) ||
                       t.EndsWith(".dialogsheet", StringComparison.Ordinal) => null,
            var t when t.Contains("pivot", StringComparison.Ordinal) => "PivotTables",
            var t when t.Contains("externallink", StringComparison.Ordinal) => "Links to other workbooks",
            var t when t.Contains("connections", StringComparison.Ordinal) || t.Contains("querytable", StringComparison.Ordinal) => "Data connections and query tables",
            _ => "Some workbook parts",
        };
        return true;
    }

    private static void RemoveDroppedReferences(XDocument sheet, ISet<string> droppedIds)
    {
        foreach (var element in sheet.Root!.Descendants().Where(e => e.Attribute(Rel + "id")?.Value is { } id && droppedIds.Contains(id)).ToList())
            element.Remove();
        var tableParts = sheet.Root.Element(M("tableParts"));
        if (tableParts is not null)
        {
            if (!tableParts.HasElements)
                tableParts.Remove();
            else
                tableParts.SetAttributeValue("count", tableParts.Elements().Count());
        }
    }

    /// <summary>Removes chart sheets and other unread sheets, remapping sheet indexes in names and views.</summary>
    private static void RemoveDroppedSheets(XDocument workbook, List<int> keptSheets, int sheetCount)
    {
        if (keptSheets.Count == sheetCount)
            return;
        var root = workbook.Root!;
        var map = new Dictionary<int, int>();
        for (var i = 0; i < keptSheets.Count; i++)
            map[keptSheets[i]] = i;

        var sheets = root.Element(M("sheets"))!.Elements(M("sheet")).ToList();
        for (var i = 0; i < sheets.Count; i++)
        {
            if (!map.ContainsKey(i))
                sheets[i].Remove();
        }
        foreach (var name in root.Element(M("definedNames"))?.Elements(M("definedName")).ToList() ?? [])
        {
            if (name.Attribute("localSheetId") is null)
                continue;
            if (map.TryGetValue(name.IntAttr("localSheetId"), out var mapped))
                name.SetAttributeValue("localSheetId", mapped);
            else
                name.Remove();
        }
        foreach (var view in root.Element(M("bookViews"))?.Elements(M("workbookView")) ?? [])
        {
            foreach (var attribute in new[] { "activeTab", "firstSheet" })
            {
                if (view.Attribute(attribute) is null)
                    continue;
                var index = view.IntAttr(attribute);
                var mapped = map.Where(m => m.Key <= index).Select(m => m.Value).DefaultIfEmpty(0).Max();
                view.SetAttributeValue(attribute, mapped);
            }
        }
    }

    private static byte[] Serialize(XDocument document)
    {
        // Text decoded from a binary part can hold characters XML cannot carry.
        XmlTextSanitizer.SanitizeInPlace(document);
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false }))
            document.Save(writer);
        return stream.ToArray();
    }
}
