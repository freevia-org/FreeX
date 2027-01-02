using Free.Shared.IO;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// Turns an Office Open XML workbook package (.xlsx/.xlsm) into an Excel Binary Workbook (.xlsb).
/// The two formats share the OPC package, relationships, themes, drawings, charts, pictures, VML,
/// document properties and the VBA project; only the SpreadsheetML parts differ. Those are
/// re-encoded as BIFF12 record streams -- workbook, worksheets, styles, shared strings and comments
/// -- and every relationship and content type is updated to match. SpreadsheetML parts this writer
/// does not encode yet are left out with a warning rather than written in a form Excel would reject.
/// </summary>
internal static class XlsbPackageWriter
{
    public const string WorkbookContentType = "application/vnd.ms-excel.sheet.binary.macroEnabled.main";
    public const string WorksheetContentType = "application/vnd.ms-excel.worksheet";
    public const string StylesContentType = "application/vnd.ms-excel.styles";
    public const string SharedStringsContentType = "application/vnd.ms-excel.sharedStrings";
    public const string CommentsContentType = "application/vnd.ms-excel.comments";
    public const string MacroSheetContentType = "application/vnd.ms-excel.macrosheet";
    public const string IntlMacroSheetContentType = "application/vnd.ms-excel.intlmacrosheet";
    internal static readonly XNamespace MacroSheetNs = "http://schemas.microsoft.com/office/excel/2006/main";

    internal const string OfficeDocumentRelType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    internal const string RelTypeBase = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";

    public static IReadOnlyList<string> Convert(Stream xlsxPackage, Stream destination)
    {
        var warnings = new XlsbWarnings();
        using var input = new ZipArchive(xlsxPackage, ZipArchiveMode.Read, leaveOpen: true);
        var package = new OpcPackage(input);

        var workbookPath = package.GetRelationships(string.Empty)
            .FirstOrDefault(r => r.Type == OfficeDocumentRelType)?.TargetPath
            ?? throw new InvalidDataException("The workbook package has no main workbook part.");
        var workbookXml = package.LoadXml(workbookPath)
            ?? throw new InvalidDataException("The workbook part is missing.");
        var workbookRels = package.GetRelationships(workbookPath);

        // Parts whose content is re-encoded (old path -> new path) and parts that are left out.
        var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var converted = new Dictionary<string, (byte[] Bytes, string ContentType)>(StringComparer.OrdinalIgnoreCase);
        var dropped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var newWorkbookPath = ChangeExtension(workbookPath);
        renamed[workbookPath] = newWorkbookPath;

        // Sheets: keep worksheets, chart sheets and Excel 4.0 macro sheets (written with a
        // worksheet's records, as Excel does), leave out dialog sheets.
        var sheetsElement = workbookXml.Root?.Element(M("sheets"));
        var sourceSheets = sheetsElement?.Elements(M("sheet")).ToList() ?? [];
        var sheets = new List<SheetEntry>();
        var sourceToKept = new Dictionary<int, int>();
        for (var i = 0; i < sourceSheets.Count; i++)
        {
            var element = sourceSheets[i];
            var relId = element.Attribute(Rel + "id")?.Value;
            var rel = workbookRels.FirstOrDefault(r => r.Id == relId);
            var isChartsheet = rel?.Type.EndsWith("/chartsheet", StringComparison.Ordinal) == true;
            var isMacroSheet = rel is not null && XlsbPackageReader.IsMacroSheetRelationship(rel.Type) && package.Exists(rel.TargetPath);
            if (rel is null || !(isChartsheet || isMacroSheet || rel.Type.EndsWith("/worksheet", StringComparison.Ordinal)))
            {
                warnings.Add($"[xlsb]: The sheet \"{element.Attr("name")}\" is a dialog sheet, which FreeX does not write to .xlsb files yet, so it was left out.");
                if (rel is not null)
                    dropped.Add(rel.TargetPath);
                continue;
            }
            sourceToKept[i] = sheets.Count;
            sheets.Add(new SheetEntry(element, rel, element.Attr("name") ?? $"Sheet{sheets.Count + 1}", isChartsheet, isMacroSheet));
        }
        if (sheets.All(s => s.IsChartsheet || s.IsMacroSheet))
            throw new InvalidDataException("An .xlsb workbook needs at least one worksheet.");

        var formulas = new XlsbFormulaWorkbook(sheets.Select(s => s.Name));
        for (var i = 0; i < sheets.Count; i++)
            if (sheets[i].IsMacroSheet)
                formulas.MacroSheets.Add(i);

        // Linked workbooks, numbered as formulas give them ([1], [2]...), each written as a BIFF12
        // externalLink part. A link that is not to a workbook (DDE, OLE) is left out with a warning.
        foreach (var reference in workbookXml.Root?.Element(M("externalReferences"))?.Elements(M("externalReference")) ?? [])
        {
            var relId = reference.Attribute(Rel + "id")?.Value;
            var rel = workbookRels.FirstOrDefault(r => r.Id == relId && !r.IsExternal);
            if (rel is null)
                continue;
            var book = package.LoadXml(rel.TargetPath) is { } xml ? XlsbExternalLinkPart.Describe(xml) : null;
            if (book is null)
            {
                // Keep the numbering of the links after it.
                formulas.AddLinkedBook(new XlsbExternalBook { Xml = new XDocument() });
                warnings.Add("[xlsb]: A DDE or OLE link is not written to .xlsb files yet, so it was left out.");
                dropped.Add(rel.TargetPath);
                continue;
            }

            book.RelId = rel.Id;
            formulas.AddLinkedBook(book);
            var path = ChangeExtension(rel.TargetPath);
            renamed[rel.TargetPath] = path;
            converted[path] = (XlsbExternalLinkPart.Write(book), XlsbExternalLinkPart.ContentType);
        }

        // Defined names first, so their indexes are fixed before any formula refers to them.
        var definedNames = new List<(XlsbDefinedName Name, string? Formula)>();
        foreach (var definedName in workbookXml.Root?.Element(M("definedNames"))?.Elements(M("definedName")) ?? [])
        {
            var scope = -1;
            if (definedName.Attribute("localSheetId") is not null)
            {
                if (!sourceToKept.TryGetValue(definedName.IntAttr("localSheetId"), out scope))
                    continue;
            }
            var rawName = definedName.Attr("name") ?? string.Empty;
            var builtIn = rawName.StartsWith("_xlnm.", StringComparison.OrdinalIgnoreCase);
            var name = new XlsbDefinedName
            {
                Name = builtIn ? rawName["_xlnm.".Length..] : rawName,
                ScopeSheet = scope,
                IsHidden = definedName.BoolAttr("hidden"),
                IsFunction = definedName.BoolAttr("function"),
                IsVbProcedure = definedName.BoolAttr("vbProcedure"),
                IsXlm = definedName.BoolAttr("xlm"),
                IsBuiltIn = builtIn,
                FunctionGroupId = definedName.IntAttr("functionGroupId"),
                Comment = definedName.Attr("comment"),
            };
            formulas.AddName(name);
            definedNames.Add((name, definedName.Value));
        }

        // Tables are written as table parts; formulas refer to them by id (PtgList), so ids must be unique.
        var tableParts = new Dictionary<string, (XElement Table, XlsbTableInfo Info)>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in sheets)
        {
            foreach (var rel in package.GetRelationships(sheet.Rel.TargetPath).Where(r => r.Type == RelTypeBase + "table" && !r.IsExternal))
            {
                var table = package.LoadXml(rel.TargetPath)?.Root;
                if (table is not null && XlsbTablePart.Describe(table, formulas.GetSheetIndex(sheet.Name)) is { } info)
                    tableParts[rel.TargetPath] = (table, info);
            }
        }
        var usedTableIds = new HashSet<int>();
        var nextTableId = tableParts.Values.Select(t => t.Info.Id).DefaultIfEmpty(0).Max() + 1;
        foreach (var path in tableParts.Keys.ToList())
        {
            var (table, info) = tableParts[path];
            if (info.Id <= 0 || !usedTableIds.Add(info.Id))
            {
                info = info with { Id = nextTableId++ };
                usedTableIds.Add(info.Id);
                table.SetAttributeValue("id", info.Id);
            }
            info.IsNative = true;
            formulas.Tables.Add(info);
            tableParts[path] = (table, info);
        }

        // PivotCaches and PivotTables. One the writer cannot encode is left out with its PivotTables.
        var pivotCaches = new List<(int CacheId, string RelId)>();
        var keptCacheParts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cache in workbookXml.Root?.Element(M("pivotCaches"))?.Elements(M("pivotCache")) ?? [])
        {
            var relId = cache.Attribute(Rel + "id")?.Value;
            var rel = workbookRels.FirstOrDefault(r => r.Id == relId && !r.IsExternal);
            if (rel is null)
                continue;
            var definition = package.LoadXml(rel.TargetPath)?.Root;
            var recordsRel = package.GetRelationships(rel.TargetPath).FirstOrDefault(r => r.Type == RelTypeBase + "pivotCacheRecords" && !r.IsExternal);
            try
            {
                if (definition is null)
                    throw new XlsbPivotNotSupportedException("its cache definition is missing");
                var records = recordsRel is null ? null : package.LoadXml(recordsRel.TargetPath)?.Root;
                var recordBytes = records is null ? null : XlsbPivotCachePart.WriteRecords(records, definition);
                var definitionBytes = XlsbPivotCachePart.WriteDefinition(definition, recordBytes is null ? null : recordsRel!.Id);
                var path = ChangeExtension(rel.TargetPath);
                renamed[rel.TargetPath] = path;
                converted[path] = (definitionBytes, XlsbPivotCachePart.DefinitionContentType);
                if (recordsRel is not null)
                {
                    if (recordBytes is null)
                    {
                        // Excel rebuilds the records from the source range when the file opens.
                        dropped.Add(recordsRel.TargetPath);
                    }
                    else
                    {
                        var recordsPath = ChangeExtension(recordsRel.TargetPath);
                        renamed[recordsRel.TargetPath] = recordsPath;
                        converted[recordsPath] = (recordBytes, XlsbPivotCachePart.RecordsContentType);
                    }
                }
                keptCacheParts.Add(rel.TargetPath);
                pivotCaches.Add((cache.IntAttr("cacheId"), rel.Id));
            }
            catch (XlsbPivotNotSupportedException ex)
            {
                warnings.Add($"[xlsb]: A PivotTable data cache could not be written to .xlsb because {ex.Message}, so the PivotTables that use it were left out.");
                dropped.Add(rel.TargetPath);
                if (recordsRel is not null)
                    dropped.Add(recordsRel.TargetPath);
            }
        }
        foreach (var sheet in sheets.Where(s => !s.IsChartsheet))
        {
            foreach (var rel in package.GetRelationships(sheet.Rel.TargetPath).Where(r => r.Type == RelTypeBase + "pivotTable" && !r.IsExternal))
            {
                var pivot = package.LoadXml(rel.TargetPath)?.Root;
                var cacheRel = package.GetRelationships(rel.TargetPath).FirstOrDefault(r => r.Type == RelTypeBase + "pivotCacheDefinition" && !r.IsExternal);
                try
                {
                    if (pivot is null)
                        throw new XlsbPivotNotSupportedException("its definition is missing");
                    if (cacheRel is null || !keptCacheParts.Contains(cacheRel.TargetPath))
                        continue; // its cache was left out (and warned about) above
                    var path = ChangeExtension(rel.TargetPath);
                    converted[path] = (XlsbPivotTablePart.Write(pivot, sheet.Name, warnings), XlsbPivotTablePart.ContentType);
                    renamed[rel.TargetPath] = path;
                }
                catch (XlsbPivotNotSupportedException ex)
                {
                    warnings.Add($"[xlsb]: The PivotTable \"{pivot?.Attr("name")}\" on sheet \"{sheet.Name}\" could not be written to .xlsb because {ex.Message}, so it was left out.");
                    dropped.Add(rel.TargetPath);
                }
                finally
                {
                    if (!renamed.ContainsKey(rel.TargetPath))
                        dropped.Add(rel.TargetPath);
                }
            }
        }

        // Styles and shared strings.
        var stylesRel = workbookRels.FirstOrDefault(r => r.Type == RelTypeBase + "styles");
        var styles = new XlsbStylesWriter(stylesRel is null ? null : package.LoadXml(stylesRel.TargetPath));
        var sstRel = workbookRels.FirstOrDefault(r => r.Type == RelTypeBase + "sharedStrings");
        var sharedStrings = XlsbSharedStringTable.FromXml(sstRel is null ? null : package.LoadXml(sstRel.TargetPath), styles);

        // Dynamic-array formulas: their cell metadata becomes the .xlsb metadata part.
        // A part with only dynamic arrays and rich values (a #SPILL! cached as #VALUE!, a picture in a
        // cell) is written whole, and the rich data parts it points into are kept as they are.
        IReadOnlySet<int> dynamicArrayCellMetadata = new HashSet<int>();
        var keepsAllMetadata = false;
        foreach (var entry in package.PartPaths)
        {
            if (renamed.ContainsKey(entry) || dropped.Contains(entry) ||
                package.GetContentType(entry)?.Contains(".sheetmetadata+xml", StringComparison.OrdinalIgnoreCase) != true)
                continue;
            var metadataXml = package.LoadXml(entry);
            var metadataPath = ChangeExtension(entry, ".bin");
            dynamicArrayCellMetadata = XlsbCellMetadata.DynamicArrayIndexes(metadataXml);
            if (XlsbCellMetadata.ToBinary(metadataXml) is { } whole)
            {
                keepsAllMetadata = true;
                renamed[entry] = metadataPath;
                converted[metadataPath] = (whole, XlsbCellMetadata.BinaryContentType);
                break;
            }

            if (dynamicArrayCellMetadata.Count == 0)
                continue;
            renamed[entry] = metadataPath;
            converted[metadataPath] = (XlsbCellMetadata.WriteDynamicArray(), XlsbCellMetadata.BinaryContentType);
            break;
        }

        var richDataHoldsOnlyErrors = package.PartPaths
            .Where(path => package.GetContentType(path)?.Contains("rdrichvaluestructure", StringComparison.OrdinalIgnoreCase) == true)
            .Select(path => package.LoadXml(path)?.Root)
            .Where(root => root is not null)
            .SelectMany(root => root!.Elements().Select(structure => (string?)structure.Attribute("t")))
            .DefaultIfEmpty("_error")
            .All(type => type == "_error");

        // Decide which other parts survive, before converting sheets (sheets need the dropped relationship ids).
        foreach (var entry in package.PartPaths)
        {
            if (renamed.ContainsKey(entry) || dropped.Contains(entry))
                continue;
            var contentType = package.GetContentType(entry);
            if (keepsAllMetadata && IsRichDataPart(contentType))
                continue; // the metadata part that points into it is written whole
            if (IsRichDataPart(contentType) && richDataHoldsOnlyErrors)
            {
                // Only the details of errors such as #SPILL!, which Excel works out again.
                dropped.Add(entry);
                continue;
            }
            if (IsDroppedSpreadsheetPart(entry, contentType, out var description))
            {
                dropped.Add(entry);
                if (description is not null)
                    warnings.Add($"[xlsb]: {description} are not written to .xlsb files yet, so they were left out.");
            }
        }

        // Worksheets and their comments.
        for (var i = 0; i < sheets.Count; i++)
        {
            var sheet = sheets[i];
            var sheetPath = sheet.Rel.TargetPath;
            var sheetRels = package.GetRelationships(sheetPath);
            var droppedIds = new HashSet<string>(
                sheetRels.Where(r => !r.IsExternal && dropped.Contains(r.TargetPath)).Select(r => r.Id),
                StringComparer.Ordinal);

            var newPath = ChangeExtension(sheetPath);
            renamed[sheetPath] = newPath;
            if (sheet.IsChartsheet)
            {
                var chartsheetXml = package.LoadXml(sheetPath) ?? new XDocument(new XElement(M("chartsheet")));
                converted[newPath] = (XlsbChartsheetPart.Write(chartsheetXml, droppedIds, warnings), XlsbChartsheetPart.ContentType);
                continue;
            }

            var sheetXml = package.LoadXml(sheetPath) ?? new XDocument(new XElement(M("worksheet")));
            var bytes = new XlsbWorksheetWriter(sheetXml, i, sheet.Name, formulas, sharedStrings, styles, warnings, droppedIds)
            {
                DynamicArrayCellMetadata = dynamicArrayCellMetadata,
                KeepsAllMetadata = keepsAllMetadata,
            }.Write();
            converted[newPath] = (bytes, !sheet.IsMacroSheet ? WorksheetContentType
                : sheet.Rel.Type.EndsWith("/xlIntlMacrosheet", StringComparison.Ordinal) ? IntlMacroSheetContentType : MacroSheetContentType);

            foreach (var tableRel in sheetRels.Where(r => tableParts.ContainsKey(r.TargetPath)))
            {
                var (table, info) = tableParts[tableRel.TargetPath];
                var tablePath = ChangeExtension(tableRel.TargetPath);
                renamed[tableRel.TargetPath] = tablePath;
                converted[tablePath] = (XlsbTablePart.Write(table, info, formulas, warnings), XlsbTablePart.ContentType);
            }

            foreach (var commentRel in sheetRels.Where(r => r.Type == RelTypeBase + "comments" && !r.IsExternal))
            {
                var commentsXml = package.LoadXml(commentRel.TargetPath);
                if (commentsXml is null)
                    continue;
                var commentPath = ChangeExtension(commentRel.TargetPath);
                renamed[commentRel.TargetPath] = commentPath;
                converted[commentPath] = (XlsbCommentsWriter.Write(commentsXml, styles), CommentsContentType);
            }
        }

        // Defined name formulas (after sheets, which may have added function names).
        var compiledNames = new Dictionary<XlsbDefinedName, XlsbCompiledFormula?>();
        foreach (var (name, formula) in definedNames)
        {
            if (string.IsNullOrWhiteSpace(formula))
            {
                compiledNames[name] = null;
                continue;
            }
            try
            {
                compiledNames[name] = XlsbFormulaCompiler.Compile(formula, formulas, XlsbFormulaKind.Name, Math.Max(0, name.ScopeSheet));
            }
            catch (XlsbFormulaException ex)
            {
                warnings.Add($"[xlsb]: The defined name \"{name.Name}\" could not be stored in .xlsb and has no formula in the saved file ({ex.Message}).");
                compiledNames[name] = null;
            }
        }

        if (stylesRel is not null)
        {
            var path = ChangeExtension(stylesRel.TargetPath);
            renamed[stylesRel.TargetPath] = path;
            converted[path] = (styles.Write(), StylesContentType);
        }
        else
        {
            var path = CombinePath(DirectoryOf(newWorkbookPath), "styles.bin");
            converted[path] = (styles.Write(), StylesContentType);
        }

        var sstPath = sstRel is not null
            ? ChangeExtension(sstRel.TargetPath)
            : CombinePath(DirectoryOf(newWorkbookPath), "sharedStrings.bin");
        if (sstRel is not null)
            renamed[sstRel.TargetPath] = sstPath;
        converted[sstPath] = (sharedStrings.Write(), SharedStringsContentType);

        var workbookBytes = XlsbWorkbookPartWriter.Write(workbookXml, sheets, sourceToKept, formulas, compiledNames, warnings, pivotCaches);
        converted[newWorkbookPath] = (workbookBytes, WorkbookContentType);

        WritePackage(package, destination, renamed, converted, dropped, workbookPath, stylesRel is null, sstRel is null);
        return warnings.Items;
    }

    internal sealed record SheetEntry(XElement Element, OpcRelationship Rel, string Name, bool IsChartsheet = false, bool IsMacroSheet = false);

    private static bool IsRichDataPart(string? contentType) =>
        contentType is not null &&
        (contentType.Contains("richdata", StringComparison.OrdinalIgnoreCase) || contentType.Contains("rdrichvalue", StringComparison.OrdinalIgnoreCase) ||
         contentType.Contains("rdarray", StringComparison.OrdinalIgnoreCase) || contentType.Contains("rdsupportingproperty", StringComparison.OrdinalIgnoreCase));

    private static bool IsDroppedSpreadsheetPart(string path, string? contentType, out string? description)
    {
        description = null;
        if (contentType is null)
            return false;
        var type = contentType.ToLowerInvariant();
        switch (type)
        {
            case var t when t.EndsWith(".calcchain+xml", StringComparison.Ordinal):
                return true; // Excel rebuilds the calculation chain
            case var t when t.Contains(".pivottable+xml", StringComparison.Ordinal) ||
                            t.Contains(".pivotcachedefinition+xml", StringComparison.Ordinal) ||
                            t.Contains(".pivotcacherecords+xml", StringComparison.Ordinal):
                description = "PivotTables";
                return true;
            case var t when t.Contains(".externallink+xml", StringComparison.Ordinal):
                description = "Links to other workbooks";
                return true;
            case var t when t.Contains(".connections+xml", StringComparison.Ordinal) ||
                            t.Contains(".querytable+xml", StringComparison.Ordinal):
                description = "Data connections and query tables";
                return true;
            case var t when t.Contains("slicer", StringComparison.Ordinal) || t.Contains("timeline", StringComparison.Ordinal):
                description = "Slicers and timelines";
                return true;
            case var t when t.Contains(".sheetmetadata+xml", StringComparison.Ordinal):
                return true; // dynamic-array metadata; arrays are written as array formulas
            case var t when t.Contains(".dialogsheet+xml", StringComparison.Ordinal):
                return true;
            case var t when t.Contains(".volatiledependencies+xml", StringComparison.Ordinal) ||
                            t.Contains(".tablesinglecells+xml", StringComparison.Ordinal) ||
                            t.Contains(".revision", StringComparison.Ordinal) ||
                            t.Contains(".usernames+xml", StringComparison.Ordinal):
                description = "Shared-workbook revisions and other legacy workbook parts";
                return true;
            case var t when t.Contains("richdata", StringComparison.Ordinal) || t.Contains("rdrichvalue", StringComparison.Ordinal) ||
                            t.Contains("rdarray", StringComparison.Ordinal) || t.Contains("rdsupportingproperty", StringComparison.Ordinal):
                description = "Pictures in cells and linked data types";
                return true;
        }
        return false;
    }

    internal static void WritePackage(
        OpcPackage package,
        Stream destination,
        IReadOnlyDictionary<string, string> renamed,
        IReadOnlyDictionary<string, (byte[] Bytes, string ContentType)> converted,
        IReadOnlySet<string> dropped,
        string workbookPath,
        bool addStylesRelationship,
        bool addSharedStringsRelationship,
        string addedPartExtension = ".bin")
    {
        using var output = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (extension, type) in package.DefaultContentTypes)
        {
            // A default that names the main workbook type would mislabel every other part with that
            // extension once the workbook part changes format; the workbook gets an override instead.
            if (type.Contains(".main", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(extension, "xml", StringComparison.OrdinalIgnoreCase))
                    defaults[extension] = "application/xml";
                continue;
            }
            defaults[extension] = type;
        }

        // Parts that are copied unchanged.
        foreach (var path in package.PartPaths)
        {
            if (renamed.ContainsKey(path) || dropped.Contains(path) || converted.ContainsKey(path))
                continue;
            if (path.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
                continue; // rewritten below
            if (dropped.Any(d => path.StartsWith(DirectoryOf(d) + "_rels/" + FileName(d) + ".rels", StringComparison.OrdinalIgnoreCase)))
                continue;
            WriteEntry(output, path, package.ReadBytes(path));
            if (package.GetOverrideContentType(path) is { } type)
                overrides[path] = type;
        }

        foreach (var (path, (bytes, contentType)) in converted)
        {
            WriteEntry(output, path, bytes);
            overrides[path] = contentType;
        }

        // Relationship parts: renamed with their source part, targets updated, links to dropped parts removed.
        foreach (var relsPath in package.PartPaths.Where(p => p.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)))
        {
            var source = OpcPackage.SourcePartOfRelationships(relsPath);
            if (source is null || dropped.Contains(source))
                continue;
            if (source.Length > 0 && !package.PartPaths.Contains(source, StringComparer.OrdinalIgnoreCase))
                continue;
            var newSource = renamed.TryGetValue(source, out var renamedSource) ? renamedSource : source;
            var document = package.LoadXml(relsPath);
            if (document?.Root is null)
                continue;

            foreach (var relationship in document.Root.Elements(PackageRel + "Relationship").ToList())
            {
                if (string.Equals(relationship.Attribute("TargetMode")?.Value, "External", StringComparison.OrdinalIgnoreCase))
                    continue;
                var target = OpcPackage.ResolveTarget(source, relationship.Attribute("Target")?.Value ?? string.Empty);
                if (dropped.Contains(target))
                {
                    relationship.Remove();
                    continue;
                }
                if (renamed.TryGetValue(target, out var newTarget))
                    relationship.SetAttributeValue("Target", OpcPackage.MakeRelativeTarget(newSource, newTarget));
                else if (!string.Equals(source, newSource, StringComparison.OrdinalIgnoreCase))
                    relationship.SetAttributeValue("Target", OpcPackage.MakeRelativeTarget(newSource, target));
            }

            if (string.Equals(source, workbookPath, StringComparison.OrdinalIgnoreCase))
            {
                var root = document.Root;
                if (addStylesRelationship)
                    AddRelationship(root, RelTypeBase + "styles", "styles" + addedPartExtension);
                if (addSharedStringsRelationship)
                    AddRelationship(root, RelTypeBase + "sharedStrings", "sharedStrings" + addedPartExtension);
            }

            WriteEntry(output, OpcPackage.RelationshipsPathFor(newSource), Serialize(document));
        }

        // Content types.
        var types = new XElement(ContentTypes + "Types");
        foreach (var (extension, contentType) in defaults.OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            types.Add(new XElement(ContentTypes + "Default",
                new XAttribute("Extension", extension),
                new XAttribute("ContentType", contentType)));
        }
        foreach (var (path, contentType) in overrides.OrderBy(o => o.Key, StringComparer.Ordinal))
        {
            types.Add(new XElement(ContentTypes + "Override",
                new XAttribute("PartName", "/" + path),
                new XAttribute("ContentType", contentType)));
        }
        WriteEntry(output, "[Content_Types].xml", Serialize(new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), types)));
    }

    private static void AddRelationship(XElement root, string type, string target)
    {
        var ids = root.Elements(PackageRel + "Relationship").Select(r => r.Attribute("Id")?.Value).ToHashSet(StringComparer.Ordinal);
        var n = 1;
        while (ids.Contains("rId" + n.ToString(CultureInfo.InvariantCulture)))
            n++;
        root.Add(new XElement(PackageRel + "Relationship",
            new XAttribute("Id", "rId" + n.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("Type", type),
            new XAttribute("Target", target)));
    }

    private static void WriteEntry(ZipArchive archive, string path, byte[] bytes)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(bytes);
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

    internal static string ChangeExtension(string path, string extension = ".bin")
    {
        var dot = path.LastIndexOf('.');
        var slash = path.LastIndexOf('/');
        return dot > slash ? path[..dot] + extension : path + extension;
    }

    internal static string DirectoryOf(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? string.Empty : path[..(slash + 1)];
    }

    private static string FileName(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? path : path[(slash + 1)..];
    }

    internal static string CombinePath(string directory, string file) => directory + file;
}

/// <summary>A relationship with its target resolved to a package part path (no leading slash).</summary>
internal sealed record OpcRelationship(string Id, string Type, string Target, string TargetPath, bool IsExternal);

/// <summary>Minimal read-only view of an OPC zip package.</summary>
internal sealed class OpcPackage
{
    private readonly ZipArchive _archive;
    private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _overrides = new(StringComparer.OrdinalIgnoreCase);

    public OpcPackage(ZipArchive archive)
    {
        _archive = archive;
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.EndsWith('/'))
                continue;
            _entries[entry.FullName.TrimStart('/')] = entry;
        }

        var types = LoadXml("[Content_Types].xml")?.Root;
        foreach (var element in types?.Elements() ?? [])
        {
            if (element.Name.LocalName == "Default" && element.Attr("Extension") is { } extension && element.Attr("ContentType") is { } type)
                DefaultContentTypes[extension] = type;
            else if (element.Name.LocalName == "Override" && element.Attr("PartName") is { } part && element.Attr("ContentType") is { } overrideType)
                _overrides[Uri.UnescapeDataString(part.TrimStart('/'))] = overrideType;
        }
    }

    public Dictionary<string, string> DefaultContentTypes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<string> PartPaths => _entries.Keys.Where(k => !string.Equals(k, "[Content_Types].xml", StringComparison.OrdinalIgnoreCase)).ToList();

    public string? GetOverrideContentType(string path) => _overrides.TryGetValue(path, out var type) ? type : null;

    public string? GetContentType(string path)
    {
        if (_overrides.TryGetValue(path, out var type))
            return type;
        var dot = path.LastIndexOf('.');
        return dot >= 0 && DefaultContentTypes.TryGetValue(path[(dot + 1)..], out var defaultType) ? defaultType : null;
    }

    public byte[] ReadBytes(string path)
    {
        if (!_entries.TryGetValue(path, out var entry))
            return [];
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    public bool Exists(string path) => _entries.ContainsKey(path);

    public XDocument? LoadXml(string path)
    {
        if (!_entries.TryGetValue(path, out var entry))
            return null;
        using var stream = entry.Open();
        return OpcXml.LoadXml(stream, LoadOptions.PreserveWhitespace);
    }

    public List<OpcRelationship> GetRelationships(string sourcePart)
    {
        var relsPath = RelationshipsPathFor(sourcePart);
        var document = LoadXml(relsPath);
        var list = new List<OpcRelationship>();
        foreach (var rel in document?.Root?.Elements(XlsbXml.PackageRel + "Relationship") ?? [])
        {
            var target = rel.Attr("Target") ?? string.Empty;
            var external = string.Equals(rel.Attr("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);
            list.Add(new OpcRelationship(
                rel.Attr("Id") ?? string.Empty,
                rel.Attr("Type") ?? string.Empty,
                target,
                external ? target : ResolveTarget(sourcePart, target),
                external));
        }
        return list;
    }

    public static string RelationshipsPathFor(string sourcePart)
    {
        if (sourcePart.Length == 0)
            return "_rels/.rels";
        var slash = sourcePart.LastIndexOf('/');
        return slash < 0
            ? "_rels/" + sourcePart + ".rels"
            : sourcePart[..(slash + 1)] + "_rels/" + sourcePart[(slash + 1)..] + ".rels";
    }

    /// <summary>The part a .rels file belongs to ("" for the package), or null when the path is not a .rels part.</summary>
    public static string? SourcePartOfRelationships(string relsPath)
    {
        if (string.Equals(relsPath, "_rels/.rels", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        var marker = relsPath.LastIndexOf("_rels/", StringComparison.OrdinalIgnoreCase);
        if (marker < 0 || !relsPath.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            return null;
        var directory = relsPath[..marker];
        var file = relsPath[(marker + "_rels/".Length)..^".rels".Length];
        return directory + file;
    }

    public static string ResolveTarget(string sourcePart, string target)
    {
        target = Uri.UnescapeDataString(target);
        if (target.StartsWith('/'))
            return Normalize(target.TrimStart('/'));
        var slash = sourcePart.LastIndexOf('/');
        var baseDirectory = slash < 0 ? string.Empty : sourcePart[..(slash + 1)];
        return Normalize(baseDirectory + target);
    }

    private static string Normalize(string path)
    {
        var parts = new List<string>();
        foreach (var segment in path.Split('/'))
        {
            if (segment is "" or ".")
                continue;
            if (segment == "..")
            {
                if (parts.Count > 0)
                    parts.RemoveAt(parts.Count - 1);
                continue;
            }
            parts.Add(segment);
        }
        return string.Join('/', parts);
    }

    public static string MakeRelativeTarget(string sourcePart, string targetPath)
    {
        var sourceDir = sourcePart.Contains('/') ? sourcePart[..sourcePart.LastIndexOf('/')].Split('/') : [];
        var target = targetPath.Split('/');
        var common = 0;
        while (common < sourceDir.Length && common < target.Length - 1 &&
               string.Equals(sourceDir[common], target[common], StringComparison.OrdinalIgnoreCase))
        {
            common++;
        }
        var builder = new StringBuilder();
        for (var i = common; i < sourceDir.Length; i++)
            builder.Append("../");
        builder.Append(string.Join('/', target.Skip(common)));
        return builder.ToString();
    }
}
