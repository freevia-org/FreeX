using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static partial class XlsxExcelCompatibilityNormalizer
{
    private const string WorksheetRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet";
    private const string DrawingRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing";
    private const string PivotCacheDefinitionRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotCacheDefinition";
    private const string PivotCacheRecordsRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotCacheRecords";
    private const string PivotTableRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotTable";
    private const string CalcChainRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/calcChain";
    private const string VolatileDependenciesPath = "xl/volatileDependencies.xml";
    private const string VolatileDependenciesContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.volatileDependencies+xml";
    private const string VolatileDependenciesRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/volatileDependencies";

    private static readonly XNamespace WorkbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelNs = OpcRelationships.Namespace;
    private static readonly XNamespace X14Ns = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";

    public static void NormalizeSourcePackageSave(Stream packageStream) =>
        NormalizeSourcePackageSave(packageStream, XlsxExcelCompatibilityNormalizationPlan.Full);

    internal static void NormalizeSourcePackageSave(
        Stream packageStream,
        XlsxExcelCompatibilityNormalizationPlan plan)
    {
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);

        var changedWorkbook = RemoveWorkbookCustomViews(archive);
        changedWorkbook |= NormalizeCorruptPivotCaches(archive);
        changedWorkbook |= NormalizeLegacyPivotTableDefinitionAttributes(archive);
        if (changedWorkbook || plan.RemoveCalcChain)
            RemoveCalcChain(archive);

        RemoveInvalidWorkbookExtensionAttributes(archive);

        var changedWorksheets = false;
        if (plan.RequiresWorksheetScan)
        {
            var worksheetPaths = GetWorkbookWorksheetPaths(archive);
            if (plan.ScanWorksheetCustomViews)
                changedWorksheets |= RemoveWorksheetCustomViews(archive, worksheetPaths);
            if (plan.ScanWorksheetFormulaText)
                changedWorksheets |= ConvertPhoneLikeFormulaText(archive, worksheetPaths);
            if (plan.ScanWorksheetDrawingTargets)
                changedWorksheets |= RemoveDuplicateWorksheetDrawingTargets(archive, worksheetPaths);
        }

        if (changedWorksheets)
            RemoveCalcChain(archive);

        NormalizeVolatileDependenciesPackageGraph(archive);
        OpcMediaTypes.PruneMissingOverrideContentTypes(archive);
    }

    private static void RemoveInvalidWorkbookExtensionAttributes(ZipArchive archive)
    {
        var workbookXml = LoadXml(archive, "xl/workbook.xml");
        var root = workbookXml?.Root;
        if (root is null)
            return;

        var changed = false;
        foreach (var workbookProperties in root
                     .Element(WorkbookNs + "extLst")?
                     .Elements(WorkbookNs + "ext")
                     .Elements(X14Ns + "workbookPr") ?? [])
        {
            var defaultImageDpi = workbookProperties.Attribute("defaultImageDpi");
            if (defaultImageDpi is null || IsValidDefaultImageDpi(defaultImageDpi.Value))
                continue;

            defaultImageDpi.Remove();
            changed = true;
        }

        if (changed)
            XlsxPackageXmlEditor.ReplaceXml(archive, "xl/workbook.xml", workbookXml!);
    }

    private static bool IsValidDefaultImageDpi(string value) =>
        value is "96" or "150" or "220";

    private static bool RemoveWorkbookCustomViews(ZipArchive archive)
    {
        var workbookXml = LoadXml(archive, "xl/workbook.xml");
        var root = workbookXml?.Root;
        if (root is null)
            return false;

        var customViews = root.Elements(WorkbookNs + "customWorkbookViews").ToList();
        if (customViews.Count == 0)
            return false;

        foreach (var customView in customViews)
            customView.Remove();

        XlsxPackageXmlEditor.ReplaceXml(archive, "xl/workbook.xml", workbookXml!);
        return true;
    }

    private static bool RemoveWorksheetCustomViews(ZipArchive archive, IReadOnlyList<string> worksheetPaths)
    {
        var changed = false;
        foreach (var worksheetPath in worksheetPaths)
        {
            var worksheetXml = LoadXml(archive, worksheetPath);
            var root = worksheetXml?.Root;
            if (root is null)
                continue;

            var customSheetViews = root.Elements(WorkbookNs + "customSheetViews").ToList();
            if (customSheetViews.Count == 0)
                continue;

            foreach (var customSheetView in customSheetViews)
                customSheetView.Remove();

            XlsxPackageXmlEditor.ReplaceXml(archive, worksheetPath, worksheetXml!);
            changed = true;
        }

        return changed;
    }

    private static bool ConvertPhoneLikeFormulaText(ZipArchive archive, IReadOnlyList<string> worksheetPaths)
    {
        var changed = false;
        foreach (var worksheetPath in worksheetPaths)
        {
            var worksheetXml = LoadXml(archive, worksheetPath);
            var root = worksheetXml?.Root;
            if (root is null)
                continue;

            var worksheetChanged = false;
            foreach (var cell in root.Descendants(WorkbookNs + "c").ToList())
            {
                var formula = cell.Element(WorkbookNs + "f");
                if (formula is null || !IsPhoneLikeFormulaText(formula.Value))
                    continue;

                var text = formula.Value.Trim();
                formula.Remove();
                cell.Elements(WorkbookNs + "v").Remove();
                cell.SetAttributeValue("t", "str");
                cell.Add(new XElement(WorkbookNs + "v", text));
                worksheetChanged = true;
            }

            if (!worksheetChanged)
                continue;

            XlsxPackageXmlEditor.ReplaceXml(archive, worksheetPath, worksheetXml!);
            changed = true;
        }

        return changed;
    }

    private static bool IsPhoneLikeFormulaText(string formulaText)
    {
        var text = formulaText.Trim();
        return text.Length > 0 &&
               text[0] == '+' &&
               text.Any(char.IsWhiteSpace) &&
               text.All(ch => char.IsDigit(ch) || ch is '+' or '-' or '.' or '(' or ')' || char.IsWhiteSpace(ch));
    }

    private static bool RemoveDuplicateWorksheetDrawingTargets(ZipArchive archive, IReadOnlyList<string> worksheetPaths)
    {
        var changed = false;
        var activeDrawingTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var worksheetPath in worksheetPaths)
        {
            var worksheetXml = LoadXml(archive, worksheetPath);
            var root = worksheetXml?.Root;
            var drawing = root?.Element(WorkbookNs + "drawing");
            var drawingRelId = drawing?.Attribute(RelNs + "id")?.Value;
            if (root is null || drawing is null || string.IsNullOrWhiteSpace(drawingRelId))
                continue;

            var relationshipsPath = XlsxPackagePath.GetRelationshipPartPath(worksheetPath);
            var relationshipsXml = LoadXml(archive, relationshipsPath);
            var relationshipsRoot = relationshipsXml?.Root;
            if (relationshipsRoot is null)
                continue;

            var drawingRelationship = FindRelationshipByIdAndType(
                relationshipsRoot,
                drawingRelId,
                DrawingRelationshipType);
            var target = drawingRelationship?.Attribute("Target")?.Value;
            if (string.IsNullOrWhiteSpace(target))
                continue;

            var resolvedTarget = XlsxPackagePath.ResolveRelationshipTarget(worksheetPath, target);
            if (activeDrawingTargets.Add(resolvedTarget))
                continue;

            drawing.Remove();
            drawingRelationship!.Remove();
            XlsxPackageXmlEditor.ReplaceXml(archive, worksheetPath, worksheetXml!);
            XlsxPackageXmlEditor.ReplaceXml(archive, relationshipsPath, relationshipsXml!);
            changed = true;
        }

        return changed;
    }

    private static bool NormalizeCorruptPivotCaches(ZipArchive archive)
    {
        var workbookXml = LoadXml(archive, "xl/workbook.xml");
        var workbookRoot = workbookXml?.Root;
        if (workbookRoot is null)
            return false;

        var workbookRelationships = LoadXml(archive, "xl/_rels/workbook.xml.rels");
        var workbookRelationshipRoot = workbookRelationships?.Root;
        if (workbookRelationshipRoot is null)
            return false;

        var changed = false;
        var cachePartByCacheId = (workbookRoot
            .Element(WorkbookNs + "pivotCaches")?
            .Elements(WorkbookNs + "pivotCache")
            .Select(cache => new
            {
                CacheId = cache.Attribute("cacheId")?.Value,
                RelationshipId = cache.Attribute(RelNs + "id")?.Value
            })
            .Where(cache => !string.IsNullOrWhiteSpace(cache.CacheId) && !string.IsNullOrWhiteSpace(cache.RelationshipId))
            .Select(cache => new
            {
                cache.CacheId,
                Part = ResolveWorkbookRelationshipTarget(workbookRelationshipRoot, cache.RelationshipId!, PivotCacheDefinitionRelationshipType)
            })
            .Where(cache => !string.IsNullOrWhiteSpace(cache.Part))
            .ToDictionary(cache => cache.CacheId!, cache => cache.Part!, StringComparer.OrdinalIgnoreCase)) ??
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (cacheId, cachePart) in cachePartByCacheId)
        {
            var cacheXml = LoadXml(archive, cachePart);
            var cacheRoot = cacheXml?.Root;
            if (cacheRoot is null)
                continue;

            var cacheFields = cacheRoot.Element(WorkbookNs + "cacheFields")?
                .Elements(WorkbookNs + "cacheField")
                .ToList() ?? [];
            // Grouping fields (Excel's "Years", "Region2") and calculated fields are databaseField="0" and
            // legitimately follow the source columns; only extra database fields mean the cache is corrupt.
            var sourceColumnCount = TryGetWorksheetSourceColumnCount(cacheRoot);
            var databaseFieldCount = cacheFields.Count(field =>
                field.Attribute("databaseField")?.Value?.Trim() is not ("0" or "false"));
            if (sourceColumnCount <= 0 || databaseFieldCount <= sourceColumnCount)
                continue;

            var pivotTables = FindPivotTablesForCache(archive, cacheId).ToList();
            if (pivotTables.Count == 0)
                continue;

            // Deleting a source column leaves the cache with more fields than the source range has
            // columns until the next refresh; Excel saves it that way and opens it again. Such a cache
            // still holds a record for each row with a value for every source field, and its pivot
            // tables name only fields it has, so it is kept.
            // Every value a record or a pivot item points at must be in its field's list, or Excel
            // refuses the file; such a cache is rebuilt.
            var sharedItemCounts = cacheFields
                .Select(field => field.Element(WorkbookNs + "sharedItems")?.Elements().Count() ?? 0)
                .ToList();
            if (HasRecordForEveryField(archive, cachePart, cacheRoot, databaseFieldCount, sharedItemCounts) &&
                pivotTables.All(pivotTable => NamesOnlyCacheFields(pivotTable.Xml.Root!, cacheFields.Count, sharedItemCounts)))
            {
                continue;
            }

            // The cache is rebuilt with a field for each source column, named as the column's header
            // reads now; the first cache field names are only a fallback, since the deleted column may
            // be any of them.
            var headers = ReadWorksheetSourceHeaders(archive, workbookRoot, workbookRelationshipRoot, cacheRoot, sourceColumnCount);
            var sanitizedFieldNames = cacheFields
                .Take(sourceColumnCount)
                .Select((field, index) => SanitizePivotFieldName(
                    headers is not null && !string.IsNullOrWhiteSpace(headers[index]) ? headers[index] : field.Attribute("name")?.Value,
                    index))
                .ToList();

            RewritePivotCacheDefinition(archive, cachePart, cacheXml!, sanitizedFieldNames);
            foreach (var pivotTable in pivotTables)
                RewritePivotTableAsRefreshableSkeleton(archive, pivotTable, cacheId, sanitizedFieldNames.Count);

            EnsurePivotCacheRecordsPart(archive, cachePart);
            changed = true;
        }

        return changed;
    }

    internal static bool NormalizeLegacyPivotTableDefinitionAttributes(ZipArchive archive)
    {
        var changed = false;
        foreach (var entry in archive.Entries.Where(entry =>
                     entry.FullName.StartsWith("xl/pivotTables/pivotTable", StringComparison.OrdinalIgnoreCase) &&
                     entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var pivotTableXml = XlsxPackageXmlEditor.LoadXml(entry);
            var root = pivotTableXml.Root;
            if (root is null || root.Name != WorkbookNs + "pivotTableDefinition")
                continue;

            var pivotTableChanged = false;
            // Legacy FreeX showRowGrandTotals was the right-hand Grand Total column, which Excel calls colGrandTotals.
            pivotTableChanged |= NormalizeLegacyGrandTotalAttribute(root, "showRowGrandTotals", "colGrandTotals");
            pivotTableChanged |= NormalizeLegacyGrandTotalAttribute(root, "showColumnGrandTotals", "rowGrandTotals");
            pivotTableChanged |= NormalizeLegacyGrandTotalAttribute(root, "showGrandTotals", "rowGrandTotals");
            pivotTableChanged |= NormalizeLegacyGrandTotalAttribute(root, "showGrandTotals", "colGrandTotals");
            pivotTableChanged |= RemoveAttribute(root, "showGrandTotals");
            pivotTableChanged |= RemoveAttribute(root, "showRowGrandTotals");
            pivotTableChanged |= RemoveAttribute(root, "showColumnGrandTotals");
            pivotTableChanged |= RemoveAttribute(root, "repeatItemLabels");
            pivotTableChanged |= RemoveAttribute(root, "blankLineAfterItems");

            if (!pivotTableChanged)
                continue;

            XlsxPackageXmlEditor.ReplaceXml(archive, entry.FullName, pivotTableXml);
            changed = true;
        }

        return changed;
    }

    private static bool NormalizeLegacyGrandTotalAttribute(XElement root, string legacyName, string schemaName)
    {
        if (root.Attribute(schemaName) is not null ||
            root.Attribute(legacyName) is not { } legacyAttribute ||
            NormalizeBooleanText(legacyAttribute.Value) is not { } normalized)
        {
            return false;
        }

        root.SetAttributeValue(schemaName, normalized);
        return true;
    }

    private static bool RemoveAttribute(XElement root, string attributeName)
    {
        var attribute = root.Attribute(attributeName);
        if (attribute is null)
            return false;

        attribute.Remove();
        return true;
    }

    private static string? NormalizeBooleanText(string? value)
    {
        var trimmed = value?.Trim();
        return trimmed?.ToLowerInvariant() switch
        {
            "1" or "true" => "1",
            "0" or "false" => "0",
            _ => null
        };
    }

    private static void RewritePivotCacheDefinition(
        ZipArchive archive,
        string cachePart,
        XDocument cacheXml,
        IReadOnlyList<string> fieldNames)
    {
        var root = cacheXml.Root!;
        var cacheSource = root.Element(WorkbookNs + "cacheSource") is { } source
            ? new XElement(source)
            : new XElement(WorkbookNs + "cacheSource", new XAttribute("type", "worksheet"));

        var rewritten = new XDocument(
            new XElement(
                WorkbookNs + "pivotCacheDefinition",
                new XAttribute(XNamespace.Xmlns + "r", RelNs.NamespaceName),
                new XAttribute(RelNs + "id", "rId1"),
                new XAttribute("refreshedVersion", "8"),
                new XAttribute("minRefreshableVersion", "3"),
                new XAttribute("recordCount", "0"),
                cacheSource,
                new XElement(
                    WorkbookNs + "cacheFields",
                    new XAttribute("count", fieldNames.Count),
                    fieldNames.Select(name =>
                        new XElement(
                            WorkbookNs + "cacheField",
                            new XAttribute("name", name),
                            new XAttribute("numFmtId", "0"),
                            new XElement(WorkbookNs + "sharedItems"))))));

        XlsxPackageXmlEditor.ReplaceXml(archive, cachePart, rewritten);
    }

    private static IEnumerable<PivotTablePartInfo> FindPivotTablesForCache(ZipArchive archive, string cacheId)
    {
        foreach (var entry in archive.Entries.Where(entry =>
                     entry.FullName.StartsWith("xl/pivotTables/pivotTable", StringComparison.OrdinalIgnoreCase) &&
                     entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            var pivotTableXml = XlsxPackageXmlEditor.LoadXml(entry);
            var root = pivotTableXml.Root;
            if (root is null || !string.Equals(root.Attribute("cacheId")?.Value, cacheId, StringComparison.OrdinalIgnoreCase))
                continue;

            yield return new PivotTablePartInfo(entry.FullName, pivotTableXml);
        }
    }

    private static void RewritePivotTableAsRefreshableSkeleton(
        ZipArchive archive,
        PivotTablePartInfo pivotTable,
        string cacheId,
        int fieldCount)
    {
        var root = pivotTable.Xml.Root!;
        var name = string.IsNullOrWhiteSpace(root.Attribute("name")?.Value)
            ? Path.GetFileNameWithoutExtension(pivotTable.Path)
            : root.Attribute("name")!.Value;
        var locationRef = root.Element(WorkbookNs + "location")?.Attribute("ref")?.Value;
        if (string.IsNullOrWhiteSpace(locationRef))
            locationRef = "A1";

        var styleName = root.Element(WorkbookNs + "pivotTableStyleInfo")?.Attribute("name")?.Value;
        if (string.IsNullOrWhiteSpace(styleName))
            styleName = "PivotStyleLight16";

        var rewritten = new XDocument(
            new XElement(
                WorkbookNs + "pivotTableDefinition",
                new XAttribute("name", name),
                new XAttribute("cacheId", cacheId),
                new XAttribute("dataCaption", "Values"),
                new XAttribute("updatedVersion", "8"),
                new XAttribute("minRefreshableVersion", "3"),
                new XAttribute("createdVersion", "8"),
                new XAttribute("useAutoFormatting", "1"),
                new XElement(
                    WorkbookNs + "location",
                    new XAttribute("ref", locationRef),
                    new XAttribute("firstHeaderRow", "1"),
                    new XAttribute("firstDataRow", "1"),
                    new XAttribute("firstDataCol", "0")),
                new XElement(
                    WorkbookNs + "pivotFields",
                    new XAttribute("count", fieldCount),
                    Enumerable.Range(0, fieldCount).Select(_ =>
                        new XElement(WorkbookNs + "pivotField", new XAttribute("showAll", "0")))),
                new XElement(
                    WorkbookNs + "pivotTableStyleInfo",
                    new XAttribute("name", styleName),
                    new XAttribute("showRowHeaders", "1"),
                    new XAttribute("showColHeaders", "1"),
                    new XAttribute("showRowStripes", "0"),
                    new XAttribute("showColStripes", "0"),
                    new XAttribute("showLastColumn", "1"))));

        XlsxPackageXmlEditor.ReplaceXml(archive, pivotTable.Path, rewritten);
    }

    private static bool NamesOnlyCacheFields(XElement pivotTableRoot, int fieldCount, IReadOnlyList<int> sharedItemCounts)
    {
        bool InRange(string? value, bool valuesField) =>
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) &&
            (index >= 0 && index < fieldCount || valuesField && index == -2);

        var pivotFields = pivotTableRoot.Element(WorkbookNs + "pivotFields")?.Elements(WorkbookNs + "pivotField").ToList() ?? [];
        var itemsInRange = pivotFields.Select((field, index) => field.Element(WorkbookNs + "items")?.Elements(WorkbookNs + "item")
                .Select(item => item.Attribute("x")?.Value)
                .Where(value => value is not null)
                .All(value => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var position) &&
                              position >= 0 &&
                              (index >= sharedItemCounts.Count || position < sharedItemCounts[index])) ?? true)
            .All(inRange => inRange);
        return pivotFields.Count == fieldCount &&
            itemsInRange &&
            pivotTableRoot.Elements(WorkbookNs + "rowFields").Concat(pivotTableRoot.Elements(WorkbookNs + "colFields"))
                .Elements(WorkbookNs + "field").All(field => InRange(field.Attribute("x")?.Value, valuesField: true)) &&
            pivotTableRoot.Elements(WorkbookNs + "pageFields").Elements(WorkbookNs + "pageField")
                .All(field => InRange(field.Attribute("fld")?.Value, valuesField: false)) &&
            pivotTableRoot.Elements(WorkbookNs + "dataFields").Elements(WorkbookNs + "dataField")
                .All(field => InRange(field.Attribute("fld")?.Value, valuesField: false));
    }

    private static bool HasRecordForEveryField(ZipArchive archive, string cachePart, XElement cacheRoot, int fieldCount, IReadOnlyList<int> sharedItemCounts)
    {
        if (cacheRoot.Attribute("invalid")?.Value?.Trim() is "1" or "true")
            return false;

        var relationships = OpcRelationships.LoadTargets(
            archive, XlsxPackagePath.GetRelationshipPartPath(cachePart), ignoreMalformed: true);
        var recordsTarget = OpcRelationships.FirstTargetByType(relationships, PivotCacheRecordsRelationshipType);
        if (string.IsNullOrWhiteSpace(recordsTarget))
            return false;

        var recordsRoot = LoadXml(archive, XlsxPackagePath.ResolveRelationshipTarget(cachePart, recordsTarget))?.Root;
        var records = recordsRoot?.Elements(WorkbookNs + "r").ToList();
        // Database fields come first in a cache, so a record's n-th value is the n-th field's.
        return records is { Count: > 0 } &&
            records.All(record => record.Elements().Count() == fieldCount &&
                                  record.Elements().Select((value, index) => (value, index)).All(pair =>
                                      pair.value.Name.LocalName != "x" ||
                                      int.TryParse(pair.value.Attribute("v")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var position) &&
                                      position >= 0 &&
                                      pair.index < sharedItemCounts.Count &&
                                      position < sharedItemCounts[pair.index]));
    }

    private static void EnsurePivotCacheRecordsPart(ZipArchive archive, string cachePart)
    {
        var recordsPath = PivotCacheRecordsPath(cachePart);
        XlsxPackageXmlEditor.ReplaceXml(
            archive,
            recordsPath,
            new XDocument(
                new XElement(
                    WorkbookNs + "pivotCacheRecords",
                    new XAttribute("count", "0"))));

        var relationshipsPath = XlsxPackagePath.GetRelationshipPartPath(cachePart);
        var relationshipsXml = OpcRelationships.CreateDocument(
            OpcRelationships.CreateRelationship(
                "rId1",
                PivotCacheRecordsRelationshipType,
                Path.GetFileName(recordsPath)));
        XlsxPackageXmlEditor.ReplaceXml(archive, relationshipsPath, relationshipsXml);

        OpcMediaTypes.EnsureOverrideContentType(
            archive,
            "/" + recordsPath,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotCacheRecords+xml");
    }

    private static string PivotCacheRecordsPath(string cachePart)
    {
        var fileName = Path.GetFileNameWithoutExtension(cachePart);
        var suffix = Regex.Match(fileName, @"\d+$").Value;
        if (string.IsNullOrWhiteSpace(suffix))
            suffix = "1";

        return "xl/pivotCache/pivotCacheRecords" + suffix + ".xml";
    }

    private static string SanitizePivotFieldName(string? name, int index) =>
        string.IsNullOrWhiteSpace(name) ? $"Field{index + 1}" : name.Trim();

    private static int TryGetWorksheetSourceColumnCount(XElement cacheRoot)
    {
        var reference = cacheRoot
            .Element(WorkbookNs + "cacheSource")?
            .Element(WorkbookNs + "worksheetSource")?
            .Attribute("ref")?
            .Value;
        if (string.IsNullOrWhiteSpace(reference))
            return 0;

        var parts = reference.Split(':', 2);
        if (parts.Length != 2)
            return 1;

        return TryGetColumnIndex(parts[0], out var first) &&
               TryGetColumnIndex(parts[1], out var last) &&
               last >= first
            ? last - first + 1
            : 0;
    }

    // The header row of a cache's worksheet source as its cells read in the saved package, or null when
    // the source is not a plain range on a sheet of this workbook.
    private static string?[]? ReadWorksheetSourceHeaders(
        ZipArchive archive,
        XElement workbookRoot,
        XElement workbookRelationshipRoot,
        XElement cacheRoot,
        int columnCount)
    {
        var source = cacheRoot.Element(WorkbookNs + "cacheSource")?.Element(WorkbookNs + "worksheetSource");
        var sheetName = source?.Attribute("sheet")?.Value;
        var reference = source?.Attribute("ref")?.Value;
        if (string.IsNullOrWhiteSpace(sheetName) || string.IsNullOrWhiteSpace(reference))
            return null;

        var first = reference.Split(':', 2)[0].Replace("$", "", StringComparison.Ordinal);
        if (!TryGetColumnIndex(first, out var firstColumn) ||
            !int.TryParse(first.TrimStart('$').SkipWhile(char.IsAsciiLetter).Where(char.IsAsciiDigit).ToArray(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var headerRow))
        {
            return null;
        }

        var relationshipId = workbookRoot.Element(WorkbookNs + "sheets")?.Elements(WorkbookNs + "sheet")
            .FirstOrDefault(sheet => string.Equals(sheet.Attribute("name")?.Value, sheetName, StringComparison.OrdinalIgnoreCase))?
            .Attribute(RelNs + "id")?.Value;
        var target = relationshipId is null
            ? null
            : workbookRelationshipRoot.Elements(PackageRelNs + "Relationship")
                .FirstOrDefault(relationship => relationship.Attribute("Id")?.Value == relationshipId)?
                .Attribute("Target")?.Value;
        var sheetRoot = string.IsNullOrWhiteSpace(target)
            ? null
            : LoadXml(archive, XlsxPackagePath.ResolveRelationshipTarget("xl/workbook.xml", target))?.Root;
        var row = sheetRoot?.Element(WorkbookNs + "sheetData")?.Elements(WorkbookNs + "row")
            .FirstOrDefault(element => element.Attribute("r")?.Value == headerRow.ToString(CultureInfo.InvariantCulture));
        if (row is null)
            return null;

        List<string>? sharedStrings = null;
        var headers = new string?[columnCount];
        foreach (var cell in row.Elements(WorkbookNs + "c"))
        {
            if (cell.Attribute("r")?.Value is not { } cellReference ||
                !TryGetColumnIndex(cellReference, out var column) ||
                column < firstColumn ||
                column - firstColumn >= columnCount)
            {
                continue;
            }

            var type = cell.Attribute("t")?.Value;
            string? text;
            if (type == "inlineStr")
            {
                text = string.Concat(cell.Element(WorkbookNs + "is")?.Descendants(WorkbookNs + "t").Select(t => t.Value) ?? []);
            }
            else if (type == "s")
            {
                sharedStrings ??= LoadXml(archive, "xl/sharedStrings.xml")?.Root?.Elements(WorkbookNs + "si")
                    .Select(item => string.Concat(item.Descendants(WorkbookNs + "t")
                        .Where(t => t.Parent?.Name != WorkbookNs + "rPh")
                        .Select(t => t.Value)))
                    .ToList() ?? [];
                text = int.TryParse(cell.Element(WorkbookNs + "v")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) &&
                       index >= 0 && index < sharedStrings.Count
                    ? sharedStrings[index]
                    : null;
            }
            else
            {
                text = cell.Element(WorkbookNs + "v")?.Value;
            }

            headers[column - firstColumn] = text;
        }

        return headers;
    }

    private static bool TryGetColumnIndex(string cellReference, out int columnIndex)
    {
        // Extract the leading column letters from a cell reference like "A1" or bare column name "A".
        var letterEnd = 0;
        while (letterEnd < cellReference.Length && char.IsAsciiLetter(cellReference[letterEnd]))
            letterEnd++;

        var colName = cellReference[..letterEnd];
        var col = CellAddress.ColumnNameToNumber(colName);
        columnIndex = (int)col;
        return columnIndex > 0;
    }

    private static string? ResolveWorkbookRelationshipTarget(XElement relationshipsRoot, string relationshipId, string relationshipType)
    {
        var relationship = FindRelationshipByIdAndType(relationshipsRoot, relationshipId, relationshipType);
        var target = relationship?.Attribute("Target")?.Value;
        return string.IsNullOrWhiteSpace(target)
            ? null
            : XlsxPackagePath.ResolveRelationshipTarget("xl/workbook.xml", target);
    }

    internal static void RemoveCalcChain(ZipArchive archive)
    {
        archive.GetEntry("xl/calcChain.xml")?.Delete();
        archive.GetEntry(VolatileDependenciesPath)?.Delete();

        var workbookRelationships = LoadXml(archive, "xl/_rels/workbook.xml.rels");
        var relationshipRoot = workbookRelationships?.Root;
        if (relationshipRoot is not null)
        {
            var calcRelationships = relationshipRoot
                .Elements(PackageRelNs + "Relationship")
                .Where(relationship =>
                    RelationshipHasTypeOrTargetsPart(relationship, CalcChainRelationshipType, "xl/calcChain.xml") ||
                    RelationshipHasTypeOrTargetsPart(relationship, VolatileDependenciesRelationshipType, VolatileDependenciesPath))
                .ToList();
            foreach (var relationship in calcRelationships)
                relationship.Remove();

            if (calcRelationships.Count > 0)
                XlsxPackageXmlEditor.ReplaceXml(archive, "xl/_rels/workbook.xml.rels", workbookRelationships!);
        }

        OpcMediaTypes.RemoveOverrideContentTypes(archive, ["/xl/calcChain.xml"]);
        OpcMediaTypes.RemoveOverrideContentTypes(archive, ["/" + VolatileDependenciesPath]);
    }

    private static void NormalizeVolatileDependenciesPackageGraph(ZipArchive archive)
    {
        if (archive.GetEntry(VolatileDependenciesPath) is null)
        {
            OpcMediaTypes.RemoveOverrideContentTypes(archive, ["/" + VolatileDependenciesPath]);
            RemoveWorkbookRelationships(
                archive,
                relationship =>
                    RelationshipHasTypeOrTargetsPart(relationship, VolatileDependenciesRelationshipType, VolatileDependenciesPath));
            return;
        }

        OpcMediaTypes.EnsureOverrideContentType(archive, "/" + VolatileDependenciesPath, VolatileDependenciesContentType);

        var workbookRelationships = LoadXml(archive, "xl/_rels/workbook.xml.rels");
        var relationshipRoot = workbookRelationships?.Root;
        if (relationshipRoot is null)
            return;

        var volatileRelationships = relationshipRoot
            .Elements(PackageRelNs + "Relationship")
            .Where(relationship =>
                RelationshipHasTypeOrTargetsPart(relationship, VolatileDependenciesRelationshipType, VolatileDependenciesPath))
            .ToList();

        var current = FindVolatileDependenciesRelationship(volatileRelationships);
        var changed = false;
        foreach (var relationship in volatileRelationships)
        {
            if (ReferenceEquals(relationship, current))
                continue;

            relationship.Remove();
            changed = true;
        }

        if (current is null)
        {
            relationshipRoot.Add(new XElement(
                PackageRelNs + "Relationship",
                new XAttribute("Id", OpcRelationships.NextRelationshipId(workbookRelationships!, PackageRelNs)),
                new XAttribute("Type", VolatileDependenciesRelationshipType),
                new XAttribute("Target", "volatileDependencies.xml")));
            changed = true;
        }
        else
        {
            if (!string.Equals(current.Attribute("Target")?.Value, "volatileDependencies.xml", StringComparison.Ordinal))
            {
                current.SetAttributeValue("Target", "volatileDependencies.xml");
                changed = true;
            }

            if (current.Attribute("TargetMode") is not null)
            {
                current.Attribute("TargetMode")!.Remove();
                changed = true;
            }
        }

        if (changed)
            XlsxPackageXmlEditor.ReplaceXml(archive, "xl/_rels/workbook.xml.rels", workbookRelationships!);
    }

    private static void RemoveWorkbookRelationships(ZipArchive archive, Func<XElement, bool> shouldRemove)
    {
        var workbookRelationships = LoadXml(archive, "xl/_rels/workbook.xml.rels");
        var relationshipRoot = workbookRelationships?.Root;
        if (relationshipRoot is null)
            return;

        var removed = false;
        foreach (var relationship in relationshipRoot.Elements(PackageRelNs + "Relationship").Where(shouldRemove).ToList())
        {
            relationship.Remove();
            removed = true;
        }

        if (removed)
            XlsxPackageXmlEditor.ReplaceXml(archive, "xl/_rels/workbook.xml.rels", workbookRelationships!);
    }

    private static XElement? FindVolatileDependenciesRelationship(IEnumerable<XElement> relationships)
    {
        foreach (var relationship in relationships)
        {
            if (RelationshipHasType(relationship, VolatileDependenciesRelationshipType) &&
                RelationshipTargetsPart(relationship, VolatileDependenciesPath))
            {
                return relationship;
            }
        }

        return null;
    }

    private static XElement? FindRelationshipByIdAndType(
        XElement relationshipsRoot,
        string relationshipId,
        string relationshipType)
    {
        foreach (var relationship in relationshipsRoot.Elements(PackageRelNs + "Relationship"))
        {
            if (RelationshipHasId(relationship, relationshipId) &&
                RelationshipHasType(relationship, relationshipType))
            {
                return relationship;
            }
        }

        return null;
    }

    private static bool RelationshipHasId(XElement relationship, string relationshipId) =>
        string.Equals(relationship.Attribute("Id")?.Value, relationshipId, StringComparison.Ordinal);

    private static bool RelationshipHasType(XElement relationship, string relationshipType) =>
        string.Equals(relationship.Attribute("Type")?.Value, relationshipType, StringComparison.OrdinalIgnoreCase);

    private static bool RelationshipHasTypeOrTargetsPart(XElement relationship, string relationshipType, string partPath) =>
        RelationshipHasType(relationship, relationshipType) || RelationshipTargetsPart(relationship, partPath);

    private static bool RelationshipTargetsPart(XElement relationship, string partPath)
    {
        if (relationship.Attribute("TargetMode") is { Value: var mode } &&
            string.Equals(mode, "External", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var target = relationship.Attribute("Target")?.Value;
        return !string.IsNullOrWhiteSpace(target) &&
               string.Equals(
                   XlsxPackagePath.ResolveRelationshipTarget("xl/workbook.xml", target),
                   partPath,
                   StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> GetWorkbookWorksheetPaths(ZipArchive archive)
    {
        var workbookXml = LoadXml(archive, "xl/workbook.xml");
        var workbookRelationships = XlsxRelationshipReader.LoadTargets(
            archive,
            "xl/_rels/workbook.xml.rels",
            "xl/workbook.xml",
            PackageRelNs);

        return workbookXml?.Root is null
            ? []
            : XlsxWorkbookSheetPathReader.GetWorkbookSheetPaths(workbookXml, workbookRelationships, WorkbookNs, RelNs)
                .Select(pair => pair.WorksheetPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
    }

    private static XDocument? LoadXml(ZipArchive archive, string path) =>
        archive.GetEntry(path) is { } entry ? XlsxPackageXmlEditor.LoadXml(entry) : null;

    private sealed record PivotTablePartInfo(string Path, XDocument Xml);
}

internal readonly record struct XlsxExcelCompatibilityNormalizationPlan(
    bool ScanWorksheetCustomViews,
    bool ScanWorksheetFormulaText,
    bool ScanWorksheetDrawingTargets)
{
    public static XlsxExcelCompatibilityNormalizationPlan Full { get; } = new(
        ScanWorksheetCustomViews: true,
        ScanWorksheetFormulaText: true,
        ScanWorksheetDrawingTargets: true);

    public bool RequiresWorksheetScan =>
        ScanWorksheetCustomViews ||
        ScanWorksheetFormulaText ||
        ScanWorksheetDrawingTargets;

    public bool RemoveCalcChain { get; init; }
}
