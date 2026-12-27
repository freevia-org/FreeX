using System.Globalization;

namespace FreeW.App.Presentation.Dialogs;

internal static class ParagraphIndentNumericTextPolicy
{
    internal static bool TryParseSignedDouble(string? text, CultureInfo culture, out double value)
    {
        ArgumentNullException.ThrowIfNull(culture);
        var trimmed = (text ?? string.Empty).Trim();
        return double.TryParse(trimmed, NumberStyles.Float, culture, out value) && double.IsFinite(value);
    }
}
