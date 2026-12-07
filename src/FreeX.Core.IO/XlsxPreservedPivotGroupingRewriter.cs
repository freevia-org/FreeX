using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Writes grouping changes made in FreeX back into the pivot cache and pivot table parts of a workbook that
/// was loaded from xlsx. Those parts are otherwise kept verbatim. A cache whose grouping still matches the
/// model is left byte for byte as it was. When grouping changed, each source field's &lt;fieldGroup&gt; is
/// regenerated, the grouping-only cache fields (Excel's "Years", "Region2") are replaced from the model, the
/// pivot tables on that cache get a matching &lt;pivotFields&gt; list, and the cache is flagged refreshOnLoad
/// so Excel rebuilds its row and column items from the new grouping when it opens the file.
/// </summary>
internal static class XlsxPreservedPivotGroupingRewriter
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>What a rewritten cache looked like before, for remapping its pivot tables' pivotFields.</summary>
    internal sealed record RewrittenCache(IReadOnlyList<string> OldFieldNames, IReadOnlyList<bool> OldIsDatabase, IReadOnlySet<int> RegroupedSourceFields);

    public static Dictionary<int, RewrittenCache> RewriteCaches(ZipArchive archive, Workbook workbook)
    {
        var result = new Dictionary<int, RewrittenCache>();
        foreach (var cache in workbook.PivotCaches)
        {
            if (string.IsNullOrWhiteSpace(cache.PackagePart) || cache.CacheId <= 0)
                continue;

            var path = XlsxPackagePath.NormalizePackagePath(cache.PackagePart);
            var entry = archive.GetEntry(path);
            if (entry is null)
                continue;

            var document = XlsxPackageXmlEditor.LoadXml(entry);
            if (document.Root is not { } root || root.Name != Ns + "pivotCacheDefinition" ||
                root.Element(Ns + "cacheFields") is not { } cacheFieldsElement)
            {
                continue;
            }

            var elements = cacheFieldsElement.Elements(Ns + "cacheField").ToList();
            var model = cache.Fields;
            if (Signatures(elements).SequenceEqual(Signatures(model)))
                continue;

            // Only grouping is rewritten here; any other drift between the part and the model is left alone.
            var hasGrouping =
                elements.Any(element => element.Element(Ns + "fieldGroup") is not null) ||
                model.Any(field => field.Grouping != PivotFieldGrouping.None || field.IsGroupingField || field.GroupParentFieldIndex is not null);
            if (!hasGrouping)
                continue;

            var sourceCount = model.TakeWhile(field => field.IsDatabaseField).Count();
            if (sourceCount > elements.Count ||
                Enumerable.Range(0, sourceCount).Any(index =>
                    !string.Equals(elements[index].Attribute("name")?.Value, model[index].Name, StringComparison.Ordinal)))
            {
                continue; // The source columns no longer line up with the preserved part; leave it alone.
            }

            var oldNames = elements.Select(element => element.Attribute("name")?.Value ?? string.Empty).ToList();
            var oldIsDatabase = elements.Select(element => !IsFalse(element.Attribute("databaseField")?.Value)).ToList();
            var normalized = Enumerable.Range(0, model.Count)
                .Select(index => XlsxPivotGroupItemsBuilder.Normalize(model, index))
                .ToList();

            var regrouped = new HashSet<int>();
            for (var index = 0; index < sourceCount; index++)
            {
                if (Signature(elements[index], index) == Signature(model[index], index))
                    continue;

                regrouped.Add(index);
                var element = elements[index];
                element.Element(Ns + "fieldGroup")?.Remove();
                if (XlsxPivotTableWriter.ToPivotCacheFieldGroupXml(normalized[index], index, Ns) is { } fieldGroup)
                {
                    if (element.Element(Ns + "sharedItems") is { } sharedItems)
                        sharedItems.AddAfterSelf(fieldGroup);
                    else
                        element.AddFirst(fieldGroup);
                }
            }

            // Grouping-only and calculated fields follow the source columns. Rebuild them from the model, keeping
            // a calculated field's original element (its formula and formatting) when it is still there.
            var oldExtras = elements.Skip(sourceCount).ToList();
            foreach (var extra in oldExtras)
                extra.Remove();

            var emptyFormatMap = new Dictionary<int, int>();
            for (var index = sourceCount; index < model.Count; index++)
            {
                var field = model[index];
                var kept = !string.IsNullOrWhiteSpace(field.Formula)
                    ? oldExtras.FirstOrDefault(element =>
                        string.Equals(element.Attribute("name")?.Value, field.Name, StringComparison.Ordinal) &&
                        element.Attribute("formula") is not null)
                    : null;
                cacheFieldsElement.Add(kept ?? XlsxPivotTableWriter.ToPivotCacheFieldXml(normalized[index], index, Ns, emptyFormatMap));
            }

            cacheFieldsElement.SetAttributeValue("count", model.Count.ToString(CultureInfo.InvariantCulture));
            root.SetAttributeValue("refreshOnLoad", "1");
            XlsxPackageXmlEditor.ReplaceXml(archive, path, document);
            result[cache.CacheId] = new RewrittenCache(oldNames, oldIsDatabase, regrouped);
        }

        return result;
    }

    /// <summary>
    /// Gives a pivot table on a rewritten cache one &lt;pivotField&gt; per cache field: source fields keep
    /// their element (a regrouped one gets items for its new group labels), grouping fields get a new element
    /// listing their group items, and calculated fields keep theirs.
    /// </summary>
    public static bool RewritePivotFields(
        XElement pivotRoot,
        PivotTableModel pivot,
        PivotCacheModel cache,
        RewrittenCache rewritten)
    {
        if (pivotRoot.Element(Ns + "pivotFields") is not { } pivotFieldsElement)
            return false;

        var oldElements = pivotFieldsElement.Elements(Ns + "pivotField").ToList();
        var model = cache.Fields;
        var normalized = Enumerable.Range(0, model.Count)
            .Select(index => XlsxPivotGroupItemsBuilder.Normalize(model, index))
            .ToList();
        var axisByIndex = new Dictionary<int, string>();
        foreach (var field in pivot.RowFields)
            axisByIndex.TryAdd(field.SourceFieldIndex, "axisRow");
        foreach (var field in pivot.ColumnFields)
            axisByIndex.TryAdd(field.SourceFieldIndex, "axisCol");
        foreach (var field in pivot.PageFields)
            axisByIndex.TryAdd(field.SourceFieldIndex, "axisPage");

        var newElements = new List<XElement>(model.Count);
        for (var index = 0; index < model.Count; index++)
        {
            var field = model[index];
            XElement? element = null;
            if (field.IsDatabaseField && index < oldElements.Count && index < rewritten.OldIsDatabase.Count && rewritten.OldIsDatabase[index])
            {
                element = oldElements[index];
                if (rewritten.RegroupedSourceFields.Contains(index) && element.Element(Ns + "items") is { } items)
                    items.ReplaceWith(ItemsXml(normalized[index].GroupItems?.Count ?? field.SharedItems?.Count ?? 0));
            }
            else if (!string.IsNullOrWhiteSpace(field.Formula))
            {
                var oldIndex = IndexOfOldField(rewritten, field.Name, index);
                element = oldIndex is { } position && position < oldElements.Count ? oldElements[position] : null;
            }

            element ??= new XElement(
                Ns + "pivotField",
                axisByIndex.TryGetValue(index, out var axis) ? new XAttribute("axis", axis) : null,
                new XAttribute("showAll", "0"),
                field.IsGroupingField ? ItemsXml(normalized[index].GroupItems?.Count ?? 0) : null);
            newElements.Add(element);
        }

        foreach (var element in oldElements)
            element.Remove();
        pivotFieldsElement.Add(newElements);
        pivotFieldsElement.SetAttributeValue("count", model.Count.ToString(CultureInfo.InvariantCulture));
        return true;
    }

    private static int? IndexOfOldField(RewrittenCache rewritten, string name, int preferred)
    {
        if (preferred < rewritten.OldFieldNames.Count && string.Equals(rewritten.OldFieldNames[preferred], name, StringComparison.Ordinal))
            return preferred;

        for (var index = 0; index < rewritten.OldFieldNames.Count; index++)
        {
            if (string.Equals(rewritten.OldFieldNames[index], name, StringComparison.Ordinal))
                return index;
        }

        return null;
    }

    // Excel's pivotField items for a grouped field: one per group label, then the subtotal item.
    private static XElement ItemsXml(int itemCount) =>
        new(
            Ns + "items",
            new XAttribute("count", (itemCount + 1).ToString(CultureInfo.InvariantCulture)),
            Enumerable.Range(0, itemCount).Select(index => new XElement(Ns + "item", new XAttribute("x", index.ToString(CultureInfo.InvariantCulture)))),
            new XElement(Ns + "item", new XAttribute("t", "default")));

    private static IEnumerable<string> Signatures(IReadOnlyList<XElement> elements) =>
        elements.Select((element, index) => Signature(element, index));

    private static IEnumerable<string> Signatures(IReadOnlyList<PivotCacheFieldModel> fields) =>
        fields.Select((field, index) => Signature(field, index));

    // The grouping facts both sides can state: name, source/derived, base, par, group-by level, manual map,
    // and a number range's bounds. A base equal to the field's own index (Excel's form) means no base.
    private static string Signature(XElement element, int index)
    {
        var fieldGroup = element.Element(Ns + "fieldGroup");
        var rangePr = fieldGroup?.Element(Ns + "rangePr");
        var discretePr = fieldGroup?.Element(Ns + "discretePr");
        var groupBy = discretePr is not null ? "discrete" : rangePr is null ? "" : rangePr.Attribute("groupBy")?.Value ?? "range";
        var baseIndex = fieldGroup is null ? null : XlsxXmlAttributeReader.ReadIntAttribute(fieldGroup, "base");
        return string.Join(
            "|",
            element.Attribute("name")?.Value ?? string.Empty,
            IsFalse(element.Attribute("databaseField")?.Value) ? "0" : "1",
            baseIndex is { } value && value != index ? value.ToString(CultureInfo.InvariantCulture) : "",
            fieldGroup?.Attribute("par")?.Value ?? "",
            groupBy,
            discretePr is null ? "" : string.Join(",", discretePr.Elements(Ns + "x").Select(x => x.Attribute("v")?.Value)),
            groupBy == "range" ? RangeText(rangePr?.Attribute("startNum")?.Value, rangePr?.Attribute("endNum")?.Value, rangePr?.Attribute("groupInterval")?.Value) : "");
    }

    private static string Signature(PivotCacheFieldModel field, int index)
    {
        var groupBy = field.Grouping switch
        {
            PivotFieldGrouping.Year => "years",
            PivotFieldGrouping.Quarter => "quarters",
            PivotFieldGrouping.Month => "months",
            PivotFieldGrouping.Day => "days",
            PivotFieldGrouping.Hour => "hours",
            PivotFieldGrouping.Minute => "minutes",
            PivotFieldGrouping.Second => "seconds",
            PivotFieldGrouping.NumberRange => "range",
            PivotFieldGrouping.Discrete => "discrete",
            _ => ""
        };
        return string.Join(
            "|",
            field.Name,
            field.IsDatabaseField ? "1" : "0",
            field.GroupBaseFieldIndex is { } value && value != index ? value.ToString(CultureInfo.InvariantCulture) : "",
            field.GroupParentFieldIndex?.ToString(CultureInfo.InvariantCulture) ?? "",
            groupBy,
            field.Grouping == PivotFieldGrouping.Discrete ? string.Join(",", field.DiscreteGroupMap ?? []) : "",
            groupBy == "range" ? RangeText(Format(field.GroupStart), Format(field.GroupEnd), Format(field.GroupInterval)) : "");
    }

    private static string? Format(double? value) => value?.ToString("R", CultureInfo.InvariantCulture);

    private static string RangeText(string? start, string? end, string? interval) =>
        string.Join(";", Canonical(start), Canonical(end), Canonical(interval));

    private static string Canonical(string? number) =>
        double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value.ToString("R", CultureInfo.InvariantCulture)
            : "";

    private static bool IsFalse(string? value) => value is "0" or "false";
}
