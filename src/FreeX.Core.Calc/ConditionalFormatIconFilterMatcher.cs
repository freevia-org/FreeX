using FreeX.Core.Model;

namespace FreeX.Core.Calc;

/// <summary>Compares an AutoFilter icon criterion with the icon resolved by the viewport evaluator.</summary>
public static class ConditionalFormatIconFilterMatcher
{
    public static bool Matches(ConditionalFormatIcon? effectiveIcon, WorksheetAutoFilterIconFilterModel filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.IconId is null || string.Equals(filter.IconSet, "NoIcons", StringComparison.OrdinalIgnoreCase))
            return effectiveIcon is null;

        return filter.IconId is { } iconId &&
               effectiveIcon is { } icon &&
               string.Equals(icon.Style, filter.IconSet, StringComparison.OrdinalIgnoreCase) &&
               icon.IconIndex == iconId;
    }
}
