using System.Globalization;

namespace FreeX.Core.Model;

/// <summary>
/// Resolves the display caption for a raw pivot-cache shared item.
/// </summary>
public static class PivotSharedItemCaptionResolver
{
    /// <summary>
    /// Resolves the display caption for an item in a pivot cache field. Group item labels are already
    /// captions; ordinary shared items need their stored OOXML kind to distinguish numeric/date
    /// values from text when formatting them for the current culture.
    /// </summary>
    public static string Resolve(PivotCacheFieldModel field, int itemIndex)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentOutOfRangeException.ThrowIfNegative(itemIndex);

        if (field.GroupItems is { } groupItems)
        {
            if (itemIndex >= groupItems.Count)
                throw new ArgumentOutOfRangeException(nameof(itemIndex));

            return groupItems[itemIndex];
        }

        if (field.SharedItems is not { } sharedItems || itemIndex >= sharedItems.Count)
            throw new ArgumentOutOfRangeException(nameof(itemIndex));

        var kind = field.SharedItemKinds is { } kinds && itemIndex < kinds.Count
            ? kinds[itemIndex]
            : (char?)null;
        return Resolve(sharedItems[itemIndex], kind, field);
    }

    public static string Resolve(string raw, char? kind, PivotCacheFieldModel? field)
    {
        if (field is null || string.IsNullOrEmpty(raw))
            return raw;

        if (kind == 'd' || (kind is null && field.ContainsDate && !field.ContainsString && !field.ContainsNumber))
        {
            if (!DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return raw;

            return field.Grouping switch
            {
                PivotFieldGrouping.Year => date.Year.ToString(CultureInfo.InvariantCulture),
                PivotFieldGrouping.Quarter => $"{date.Year}-Q{((date.Month - 1) / 3) + 1}",
                PivotFieldGrouping.Month => date.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                PivotFieldGrouping.Day => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                _ => date.ToShortDateString()
            };
        }

        if (kind == 'n' || (kind is null && field.ContainsNumber && !field.ContainsString && !field.ContainsDate))
        {
            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                ? number.ToString(CultureInfo.CurrentCulture)
                : raw;
        }

        return raw;
    }
}
