using Free.Shared.Ribbon;
using FreeX.Core.Model;
using System.Globalization;
using CellHAlign = FreeX.Core.Model.HorizontalAlignment;
using CellVAlign = FreeX.Core.Model.VerticalAlignment;

namespace FreeX.App.Presentation.Ribbon;

/// <summary>
/// Publishes the active-cell formatting projection consumed by the Home ribbon. The mapping from model
/// formatting to canonical command ids is renderer-neutral so WPF and Avalonia cannot drift on which
/// alignment, font, or wrapping controls appear selected.
/// </summary>
public static class WorkbookHomeFormatRibbonStatePublisher
{
    // Stable values used by the Home number-format gallery.
    private const string CurrencyGalleryKey = "$#,##0.00";
    private const string AccountingGalleryKey = "_($* #,##0.00_);_($* (#,##0.00);_($* \"-\"??_);_(@_)";

    public static void Publish(IRibbonStateStore stateStore, ToolbarVisualState state)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        ArgumentNullException.ThrowIfNull(state);

        stateStore.SetChecked("Bold", state.Bold);
        stateStore.SetChecked("Italic", state.Italic);
        stateStore.SetChecked("Underline", state.Underline);
        stateStore.SetChecked("Strikethrough", state.Strikethrough);
        stateStore.SetChecked("Top Align", state.VerticalAlignment == CellVAlign.Top);
        stateStore.SetChecked("Middle Align", state.VerticalAlignment == CellVAlign.Center);
        stateStore.SetChecked("Bottom Align", state.VerticalAlignment == CellVAlign.Bottom);
        stateStore.SetChecked("Align Left", state.HorizontalAlignment == CellHAlign.Left);
        stateStore.SetChecked("Center", state.HorizontalAlignment == CellHAlign.Center);
        stateStore.SetChecked("Align Right", state.HorizontalAlignment == CellHAlign.Right);
        stateStore.SetChecked("Wrap Text", state.WrapText);
        stateStore.SetValue("Font", state.FontName);
        stateStore.SetValue("Font Size", state.FontSizeText);
        stateStore.SetValue("Number Format", NormalizeNumberFormatForDisplay(state.NumberFormatText));
    }

    /// <summary>
    /// Excel stores the formats it applies with the currency symbol quoted and literal parentheses
    /// escaped (<c>_("$"* \(#,##0.00\)...</c> for Accounting). The Number Format box matches its
    /// choices by format code, so an Excel-made workbook showed the raw code instead of "Accounting".
    /// </summary>
    public static string NormalizeNumberFormatForDisplay(string numberFormat, CultureInfo? culture = null)
    {
        // The Percentage choice uses 0% as its key and applies 0.00%.
        if (numberFormat == "0.00%")
            return "0%";
        if (string.IsNullOrEmpty(numberFormat))
            return numberFormat;

        var normalized = NormalizeCurrencyLiterals(numberFormat);
        // The gallery keys are stable even when the applied default uses a local currency.
        if (normalized == NormalizeCurrencyLiterals(DefaultCurrencyFormats.Currency(culture)))
            return CurrencyGalleryKey;
        if (normalized == NormalizeCurrencyLiterals(DefaultCurrencyFormats.Accounting(culture: culture)))
            return AccountingGalleryKey;

        return normalized;
    }

    private static string NormalizeCurrencyLiterals(string numberFormat) =>
        QuotedCurrencySymbol.Replace(numberFormat, match => match.Groups[1].Value)
            .Replace("\\(", "(", StringComparison.Ordinal)
            .Replace("\\)", ")", StringComparison.Ordinal);

    private static readonly System.Text.RegularExpressions.Regex QuotedCurrencySymbol =
        new("\"([$\u20AC\u00A3\u00A5])\"", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
}
