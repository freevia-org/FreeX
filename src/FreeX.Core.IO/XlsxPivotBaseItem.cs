using System.Globalization;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Converts a pivot data field's "Show Values As" base item between FreeX's model, which keeps the
/// item's name (or "(previous)" / "(next)"), and CT_DataField/@baseItem, which is an index into the
/// base field's pivotField/items list (ECMA-376 18.10.1.20). Excel stores "(previous)" and "(next)" as
/// the special indexes 1048828 and 1048829.
/// </summary>
internal static class XlsxPivotBaseItem
{
    public const int Previous = 0x1000FC;
    public const int Next = 0x1000FD;
    public const string PreviousName = "(previous)";
    public const string NextName = "(next)";

    /// <summary>Show Values As modes that compare against a base item.</summary>
    public static bool UsesBaseItem(PivotShowValuesAs showValuesAs) =>
        showValuesAs is PivotShowValuesAs.DifferenceFrom
            or PivotShowValuesAs.PercentDifferenceFrom
            or PivotShowValuesAs.PercentOf;

    /// <summary>
    /// The attribute text to write for <paramref name="field"/>'s base item, or null to leave it out.
    /// The index is the item's position in the cache field's item list, which is also the position the
    /// writer gives it in the base field's pivotField/items list.
    /// </summary>
    public static string? ToAttributeText(
        PivotDataFieldModel field,
        PivotCacheModel? cache,
        XElement? pivotFieldsElement = null,
        XNamespace? workbookNs = null)
    {
        var baseItem = field.BaseItem?.Trim();
        if (string.IsNullOrEmpty(baseItem))
            return null;
        if (string.Equals(baseItem, PreviousName, StringComparison.OrdinalIgnoreCase))
            return Previous.ToString(CultureInfo.InvariantCulture);
        if (string.Equals(baseItem, NextName, StringComparison.OrdinalIgnoreCase))
            return Next.ToString(CultureInfo.InvariantCulture);

        if (UsesBaseItem(field.ShowValuesAs) && FindItemIndex(cache, field.BaseFieldIndex, baseItem) is { } index)
        {
            // An existing items list (a file opened from disk) may order items differently from the
            // cache: point at the item whose x is the cache index.
            var pivotItems = workbookNs is null || field.BaseFieldIndex is not { } fieldIndex
                ? null
                : pivotFieldsElement?
                    .Elements(workbookNs + "pivotField")
                    .ElementAtOrDefault(fieldIndex)?
                    .Element(workbookNs + "items")?
                    .Elements(workbookNs + "item")
                    .ToList();
            if (pivotItems is { Count: > 1 })
            {
                for (var position = 0; position < pivotItems.Count; position++)
                {
                    if (pivotItems[position].Attribute("t") is null or { Value: "data" } &&
                        XlsxXmlAttributeReader.ReadIntAttribute(pivotItems[position], "x") == index)
                    {
                        return position.ToString(CultureInfo.InvariantCulture);
                    }
                }
            }

            return index.ToString(CultureInfo.InvariantCulture);
        }

        // An index read from a file whose item list could not be resolved stays as it was; a name that
        // matches no item cannot be written (baseItem must be a number), so it is left out.
        return int.TryParse(baseItem, NumberStyles.None, CultureInfo.InvariantCulture, out _) ? baseItem : null;
    }

    /// <summary>
    /// The model's base item for a CT_DataField/@baseItem value: the item's name for the modes that
    /// use one, "(previous)" / "(next)" for Excel's special indexes, otherwise the text as written.
    /// </summary>
    public static string? FromAttributeText(
        string? text,
        PivotShowValuesAs showValuesAs,
        int? baseFieldIndex,
        XElement? pivotFieldsElement,
        XNamespace workbookNs,
        PivotCacheModel? cache)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
            return text; // FreeX builds before this fix wrote the item's name.
        if (index == Previous)
            return PreviousName;
        if (index == Next)
            return NextName;
        if (!UsesBaseItem(showValuesAs))
            return text;

        return ResolveItemName(index, baseFieldIndex, pivotFieldsElement, workbookNs, cache) ?? text;
    }

    public static int? FindItemIndex(PivotCacheModel? cache, int? baseFieldIndex, string name)
    {
        var items = CacheItems(cache, baseFieldIndex);
        if (items is null || DroppedItems(cache!, baseFieldIndex!.Value))
            return null;

        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i], name, StringComparison.Ordinal))
                return i;
        }
        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i], name, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        if (double.TryParse(name, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (double.TryParse(items[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var candidate) && candidate == number)
                    return i;
            }
        }
        return null;
    }

    private static string? ResolveItemName(
        int index,
        int? baseFieldIndex,
        XElement? pivotFieldsElement,
        XNamespace workbookNs,
        PivotCacheModel? cache)
    {
        if (baseFieldIndex is not { } fieldIndex || fieldIndex < 0 || index < 0)
            return null;
        var items = CacheItems(cache, fieldIndex);
        if (items is null)
            return null;

        var cacheIndex = index;
        var pivotItems = pivotFieldsElement?
            .Elements(workbookNs + "pivotField")
            .ElementAtOrDefault(fieldIndex)?
            .Element(workbookNs + "items")?
            .Elements(workbookNs + "item")
            .ToList();
        if (pivotItems is { Count: > 0 })
        {
            if (index >= pivotItems.Count ||
                XlsxXmlAttributeReader.ReadIntAttribute(pivotItems[index], "x") is not { } x ||
                pivotItems[index].Attribute("t") is { Value: not "data" })
            {
                // A pivotField with only its default subtotal item lists no data items; fall back to
                // the cache order Excel uses when it builds the list.
                if (pivotItems.Count > 1)
                    return null;
            }
            else
            {
                cacheIndex = x;
            }
        }

        return DroppedItems(cache!, fieldIndex) || cacheIndex >= items.Count ? null : items[cacheIndex];
    }

    // The cache reader leaves out missing and error shared items, which shifts the indexes after them;
    // only trust a position when nothing was left out.
    private static bool DroppedItems(PivotCacheModel cache, int fieldIndex)
    {
        var field = cache.Fields[fieldIndex];
        return field.GroupItems is not { Count: > 0 } &&
               field.SharedItemCount is { } declared &&
               declared > (field.SharedItems?.Count ?? 0);
    }

    private static IReadOnlyList<string>? CacheItems(PivotCacheModel? cache, int? baseFieldIndex)
    {
        if (cache is null || baseFieldIndex is not { } fieldIndex || fieldIndex < 0 || fieldIndex >= cache.Fields.Count)
            return null;
        var field = cache.Fields[fieldIndex];
        return field.GroupItems is { Count: > 0 } groupItems ? groupItems : field.SharedItems;
    }
}
