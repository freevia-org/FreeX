using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static partial class XlsxPivotTableWriter
{
    /// <summary>
    /// A file's pivot cache and pivot tables are kept as the file had them and patched on save. A
    /// refresh after a column of the source range was inserted or deleted gives the cache other fields
    /// (PivotTableRefreshService): the kept parts then no longer fit the model, so the cache, its
    /// records and every pivot table on it are written again from the model, in the same parts.
    /// </summary>
    internal static void RewriteRestructuredPreservedCaches(Stream packageStream, Workbook workbook, PivotNumberFormatIdMap numberFormatIdMap)
    {
        XNamespace workbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace packageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);
        var calculatedFieldsByCacheId = GetCalculatedFieldsByCacheId(workbook);
        var calculatedItemsByCacheId = GetCalculatedItemsByCacheId(workbook);

        foreach (var cache in workbook.PivotCaches)
        {
            if (string.IsNullOrWhiteSpace(cache.PackagePart))
                continue;

            var cachePath = XlsxPackagePath.NormalizePackagePath(cache.PackagePart);
            if (archive.GetEntry(cachePath) is not { } cacheEntry ||
                XlsxPackageXmlEditor.LoadXml(cacheEntry).Root is not { } cacheRoot)
            {
                continue;
            }

            var keptNames = cacheRoot.Element(workbookNs + "cacheFields")?.Elements(workbookNs + "cacheField")
                .Where(field => field.Attribute("formula") is null)
                .Select(field => field.Attribute("name")?.Value)
                .ToList() ?? [];
            if (keptNames.SequenceEqual(cache.Fields.Select(field => (string?)field.Name), StringComparer.Ordinal))
                continue;

            var pivotTables = workbook.Sheets.SelectMany(sheet => sheet.PivotTables)
                .Where(pivot => pivot.CacheId == cache.CacheId)
                .ToList();
            if (pivotTables.Any(pivot => string.IsNullOrWhiteSpace(pivot.PackagePart) ||
                                         archive.GetEntry(XlsxPackagePath.NormalizePackagePath(pivot.PackagePart)) is null))
            {
                continue;
            }

            var calculatedFields = calculatedFieldsByCacheId.TryGetValue(cache.CacheId, out var fields) ? fields : [];
            var calculatedItems = calculatedItemsByCacheId.TryGetValue(cache.CacheId, out var items) ? items : [];
            var records = ToPivotCacheRecordsXml(cache, workbook, workbookNs);
            ResyncPivotCacheFieldTypeMetadata(cache, workbook);

            // The records keep their part; the cache's relationships are written again to point at it.
            var cacheRelsPath = XlsxPackagePath.GetRelationshipPartPath(cachePath);
            var recordsPath = archive.GetEntry(cacheRelsPath) is { } cacheRelsEntry
                ? XlsxPackageXmlEditor.LoadXml(cacheRelsEntry).Root?.Elements(packageRelNs + "Relationship")
                    .Where(relationship => relationship.Attribute("Type")?.Value == PivotCacheRecordsRelationshipType &&
                                           relationship.Attribute("TargetMode") is null)
                    .Select(relationship => XlsxPackagePath.ResolveRelationshipTarget(cachePath, relationship.Attribute("Target")!.Value))
                    .FirstOrDefault()
                : null;
            recordsPath ??= cachePath.Replace("pivotCacheDefinition", "pivotCacheRecords", StringComparison.OrdinalIgnoreCase);
            const string recordsRelId = "rId1";
            var cacheXml = ToPivotCacheDefinitionXml(
                cache, calculatedFields, calculatedItems, workbookNs, relNs, recordsRelId, records.RecordCount, numberFormatIdMap);
            PointRecordsAtSharedItems(records.Document, cacheXml, workbookNs);
            var sharedItemIndexes = IndexSharedItems(cacheXml, workbookNs);
            XlsxPackageXmlEditor.ReplaceXml(archive, cachePath, cacheXml);
            XlsxPackageXmlEditor.ReplaceXml(archive, recordsPath, records.Document);
            XlsxPackageXmlEditor.ReplaceXml(archive, cacheRelsPath, ToPivotCacheDefinitionRelsXml(packageRelNs, cachePath, recordsPath, recordsRelId));
            XlsxPackageXmlEditor.EnsureSpecificContentType(archive, $"/{recordsPath}", "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotCacheRecords+xml");

            foreach (var pivot in pivotTables)
            {
                var pivotPath = XlsxPackagePath.NormalizePackagePath(pivot.PackagePart);
                var pivotRelsPath = XlsxPackagePath.GetRelationshipPartPath(pivotPath);
                const string cacheRelId = "rIdPivotCache";
                var calculatedFieldIndexes = CreateCalculatedFieldIndexMap(cache, calculatedFields);
                // The workbook names the cache by the id the file gave it, which the pivot table keeps.
                var keptCacheId = XlsxPackageXmlEditor.LoadXml(archive.GetEntry(pivotPath)!).Root?.Attribute("cacheId")?.Value;
                var pivotXml = ToPivotTableDefinitionXml(pivot, cache, calculatedFieldIndexes, workbookNs, cacheRelId, numberFormatIdMap);
                if (keptCacheId is not null)
                    pivotXml.Root!.SetAttributeValue("cacheId", keptCacheId);
                ListAxisFieldItems(pivotXml, sharedItemIndexes, workbookNs);
                XlsxPackageXmlEditor.ReplaceXml(archive, pivotPath, pivotXml);
                XlsxPackageXmlEditor.ReplaceXml(archive, pivotRelsPath, new XDocument(
                    new XElement(packageRelNs + "Relationships",
                        new XElement(packageRelNs + "Relationship",
                            new XAttribute("Id", cacheRelId),
                            new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotCacheDefinition"),
                            new XAttribute("Target", XlsxPackagePath.GetRelationshipTarget(pivotPath, cachePath))))));
            }
        }
    }

    // Each cache field's value list, by the value's element and text, in database-field order (the order
    // records list their values in).
    private static List<Dictionary<(string Kind, string Value), int>> IndexSharedItems(XDocument cacheXml, XNamespace workbookNs) =>
        cacheXml.Root?.Element(workbookNs + "cacheFields")?.Elements(workbookNs + "cacheField")
            .Where(field => field.Attribute("databaseField")?.Value != "0")
            .Select(field =>
            {
                // Excel refuses a value list that does not say how many values it holds.
                if (field.Element(workbookNs + "sharedItems") is { } listed && listed.HasElements)
                {
                    listed.SetAttributeValue("count", listed.Elements().Count());
                    // Nor one of numbers or dates only that, by leaving the type flags out, says it
                    // holds text too.
                    if (listed.Elements().All(item => item.Name.LocalName is "n" or "d"))
                    {
                        listed.SetAttributeValue("containsSemiMixedTypes", "0");
                        listed.SetAttributeValue("containsString", "0");
                        if (listed.Elements().All(item => item.Name.LocalName == "d"))
                            listed.SetAttributeValue("containsNonDate", "0");
                    }
                }
                var index = new Dictionary<(string Kind, string Value), int>();
                var position = 0;
                foreach (var item in field.Element(workbookNs + "sharedItems")?.Elements() ?? [])
                    index.TryAdd((item.Name.LocalName, item.Attribute("v")?.Value ?? ""), position++);
                return index;
            })
            .ToList() ?? [];

    // Excel refuses a cache whose field lists its values while the records write them out instead of
    // pointing at them, so a value found in its field's list becomes an index into it, as Excel saves it.
    // A field whose column is gone from the source keeps its values until a refresh but has no record
    // value left; Excel saves that as a blank value in the field's list.
    private static void PointRecordsAtSharedItems(XDocument records, XDocument cacheXml, XNamespace workbookNs)
    {
        var sharedItemIndexes = IndexSharedItems(cacheXml, workbookNs);
        var lists = cacheXml.Root?.Element(workbookNs + "cacheFields")?.Elements(workbookNs + "cacheField")
            .Where(field => field.Attribute("databaseField")?.Value != "0")
            .Select(field => field.Element(workbookNs + "sharedItems"))
            .ToList() ?? [];
        foreach (var record in records.Root?.Elements(workbookNs + "r") ?? [])
        {
            var values = record.Elements().ToList();
            for (var index = 0; index < values.Count && index < sharedItemIndexes.Count; index++)
            {
                var value = values[index];
                if (value.Name.LocalName == "m" &&
                    sharedItemIndexes[index].Count > 0 &&
                    !sharedItemIndexes[index].ContainsKey(("m", "")) &&
                    lists[index] is { } list)
                {
                    list.Add(new XElement(workbookNs + "m"));
                    list.SetAttributeValue("containsBlank", "1");
                    list.SetAttributeValue("count", list.Elements().Count());
                    sharedItemIndexes[index][("m", "")] = sharedItemIndexes[index].Count;
                }

                if (value.Name.LocalName == "x" ||
                    !sharedItemIndexes[index].TryGetValue((value.Name.LocalName, value.Attribute("v")?.Value ?? ""), out var position))
                {
                    continue;
                }

                value.ReplaceWith(new XElement(workbookNs + "x", new XAttribute("v", position)));
            }
        }
    }

    // A pivot table written from the model gives every field a lone default item. Excel saves no item
    // list on a field that is on no axis, refuses a default item on a field without subtotals, and lists
    // an axis field's values; write it that way.
    private static void ListAxisFieldItems(XDocument pivotXml, List<Dictionary<(string Kind, string Value), int>> sharedItemIndexes, XNamespace workbookNs)
    {
        var fields = pivotXml.Root?.Element(workbookNs + "pivotFields")?.Elements(workbookNs + "pivotField").ToList() ?? [];
        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            var items = field.Element(workbookNs + "items");
            if (items is null ||
                items.Elements().Count() != 1 ||
                items.Elements().Single().Attribute("t")?.Value != "default")
            {
                continue;
            }

            var withDefault = field.Attribute("defaultSubtotal")?.Value != "0";
            var valueCount = index < sharedItemIndexes.Count ? sharedItemIndexes[index].Count : 0;
            if (field.Attribute("axis") is null || valueCount == 0)
            {
                if (field.Attribute("axis") is null || !withDefault)
                    items.Remove();
                continue;
            }

            var listed = Enumerable.Range(0, valueCount)
                .Select(position => new XElement(workbookNs + "item", new XAttribute("x", position)))
                .ToList();
            if (withDefault)
                listed.Add(new XElement(workbookNs + "item", new XAttribute("t", "default")));
            items.ReplaceWith(new XElement(workbookNs + "items", new XAttribute("count", listed.Count), listed));
        }
    }
}
