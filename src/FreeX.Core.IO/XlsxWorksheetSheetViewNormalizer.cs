using System.Globalization;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static class XlsxWorksheetSheetViewNormalizer
{
    private static readonly XNamespace WorksheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly IReadOnlySet<string> EmptyAttributes = new HashSet<string>(StringComparer.Ordinal);
    private static readonly IReadOnlySet<string> SheetViewAttributes =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "workbookViewId",
            "windowProtection",
            "showFormulas",
            "showGridLines",
            "showRowColHeaders",
            "showZeros",
            "rightToLeft",
            "tabSelected",
            "showRuler",
            "showOutlineSymbols",
            "defaultGridColor",
            "showWhiteSpace",
            "view",
            "topLeftCell",
            "colorId",
            "zoomScale",
            "zoomScaleNormal",
            "zoomScaleSheetLayoutView",
            "zoomScalePageLayoutView"
        };

    private static readonly IReadOnlySet<string> PaneAttributes =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "xSplit",
            "ySplit",
            "topLeftCell",
            "activePane",
            "state"
        };

    private static readonly IReadOnlySet<string> SelectionAttributes =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "pane",
            "activeCell",
            "activeCellId",
            "sqref"
        };

    private static readonly HashSet<string> ValidViewModes =
    [
        "normal",
        "pageBreakPreview",
        "pageLayout"
    ];

    private static readonly HashSet<string> ValidPaneValues =
    [
        "bottomRight",
        "topRight",
        "bottomLeft",
        "topLeft"
    ];

    private static readonly HashSet<string> ValidPaneStates =
    [
        "split",
        "frozen",
        "frozenSplit"
    ];

    private static readonly string[] SheetViewBooleanAttributes =
    [
        "windowProtection",
        "showFormulas",
        "showGridLines",
        "showRowColHeaders",
        "showZeros",
        "rightToLeft",
        "tabSelected",
        "showRuler",
        "showOutlineSymbols",
        "defaultGridColor",
        "showWhiteSpace"
    ];

    private static readonly string[] SheetViewUnsignedIntAttributes =
    [
        "colorId",
        "zoomScale",
        "zoomScaleNormal",
        "zoomScaleSheetLayoutView",
        "zoomScalePageLayoutView"
    ];

    public static bool NormalizeSheetViewsElement(XElement sheetViews)
    {
        var changed = XlsxXmlNormalizationHelpers.RemoveUnknownAttributes(sheetViews, EmptyAttributes);
        foreach (var sheetView in sheetViews.Elements(WorksheetNs + "sheetView"))
            changed |= NormalizeSheetViewElement(sheetView);

        return changed;
    }

    public static bool NormalizeWorksheetRoot(XElement worksheetRoot)
    {
        var changed = false;
        if (worksheetRoot.Element(WorksheetNs + "sheetViews") is { } sheetViews)
            changed |= NormalizeSheetViewsElement(sheetViews);
        if (worksheetRoot.Element(WorksheetNs + "customSheetViews") is { } customViews)
        {
            foreach (var customView in customViews.Elements(WorksheetNs + "customSheetView"))
                changed |= RepairFrozenPane(customView);
        }

        return changed;
    }

    /// <summary>
    /// Whether a sheet view (or custom view) has a frozen pane that Excel refuses: one that names a
    /// pane it does not make (frozen rows only with the bottom-right pane active, say), in its
    /// active pane or a selection, or one that freezes nothing. An older FreeX saved such a pane
    /// after a delete took every frozen column or row. A zero split on its own is valid (FreeX
    /// writes <c>xSplit="0"</c> for a rows-only freeze, and Excel opens it), so it is not flagged.
    /// </summary>
    public static bool HasInconsistentFrozenPane(XElement view) =>
        view.Element(WorksheetNs + "pane") is { } pane && FrozenPanes(pane) is { } panes &&
        (panes.Count == 1 ||
         (pane.Attribute("activePane")?.Value ?? "topLeft") is var active && !panes.Contains(active) ||
         view.Elements(WorksheetNs + "selection").Any(selection => (selection.Attribute("pane")?.Value ?? "topLeft") is var name && !panes.Contains(name)));

    /// <summary>
    /// Makes a frozen pane name only panes that exist, as Excel writes it: the active pane is the
    /// bottom-right one when rows and columns are frozen, the bottom-left one for rows only and the
    /// top-right one for columns only; selections of other panes go; a zero split is left out; and
    /// a pane that freezes nothing goes with its selections.
    /// </summary>
    public static bool RepairFrozenPane(XElement view)
    {
        if (!HasInconsistentFrozenPane(view))
            return false;

        var pane = view.Element(WorksheetNs + "pane")!;
        var panes = FrozenPanes(pane)!;
        if (panes.Count == 1)
        {
            pane.Remove();
            foreach (var selection in view.Elements(WorksheetNs + "selection").Where(selection => selection.Attribute("pane") is not null).ToList())
                selection.Remove();
            return true;
        }

        if (pane.Attribute("xSplit")?.Value is "0") pane.Attribute("xSplit")!.Remove();
        if (pane.Attribute("ySplit")?.Value is "0") pane.Attribute("ySplit")!.Remove();
        if ((pane.Attribute("activePane")?.Value ?? "topLeft") is var active && !panes.Contains(active))
            pane.SetAttributeValue("activePane", panes.Contains("bottomRight") ? "bottomRight" : panes.Contains("bottomLeft") ? "bottomLeft" : "topRight");
        foreach (var selection in view.Elements(WorksheetNs + "selection")
                     .Where(selection => selection.Attribute("pane")?.Value is { } name && !panes.Contains(name))
                     .ToList())
        {
            selection.Remove();
        }

        return true;
    }

    // The panes a frozen pane makes, or null for a split pane (whose splits are positions).
    private static HashSet<string>? FrozenPanes(XElement pane)
    {
        if (pane.Attribute("state")?.Value is not ("frozen" or "frozenSplit"))
            return null;

        var columns = double.TryParse(pane.Attribute("xSplit")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.IsFinite(x) && x > 0;
        var rows = double.TryParse(pane.Attribute("ySplit")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) && double.IsFinite(y) && y > 0;
        var panes = new HashSet<string>(StringComparer.Ordinal) { "topLeft" };
        if (columns) panes.Add("topRight");
        if (rows) panes.Add("bottomLeft");
        if (columns && rows) panes.Add("bottomRight");
        return panes;
    }

    public static bool NormalizeSheetViewElement(XElement sheetView)
    {
        var changed = XlsxXmlNormalizationHelpers.RemoveUnknownAttributes(sheetView, SheetViewAttributes);

        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(sheetView, "workbookViewId", XlsxXmlNormalizationHelpers.NormalizeRequiredUnsignedInt);
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(sheetView, "view", value => XlsxXmlNormalizationHelpers.NormalizeToken(value, ValidViewModes));
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(sheetView, "topLeftCell", NormalizeCellReference);

        foreach (var attributeName in SheetViewBooleanAttributes)
            changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(sheetView, attributeName, XlsxXmlNormalizationHelpers.NormalizeBoolean);
        foreach (var attributeName in SheetViewUnsignedIntAttributes)
            changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(sheetView, attributeName, XlsxXmlNormalizationHelpers.NormalizeUnsignedIntOrNull);

        foreach (var pane in sheetView.Elements(WorksheetNs + "pane"))
            changed |= NormalizePaneElement(pane);
        foreach (var selection in sheetView.Elements(WorksheetNs + "selection"))
            changed |= NormalizeSelectionElement(selection);
        changed |= RepairFrozenPane(sheetView);

        return changed;
    }

    private static bool NormalizePaneElement(XElement pane)
    {
        var changed = XlsxXmlNormalizationHelpers.RemoveUnknownAttributes(pane, PaneAttributes);
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(pane, "xSplit", NormalizeDouble);
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(pane, "ySplit", NormalizeDouble);
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(pane, "topLeftCell", NormalizeCellReference);
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(pane, "activePane", value => XlsxXmlNormalizationHelpers.NormalizeToken(value, ValidPaneValues));
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(pane, "state", value => XlsxXmlNormalizationHelpers.NormalizeToken(value, ValidPaneStates));
        return changed;
    }

    private static bool NormalizeSelectionElement(XElement selection)
    {
        var changed = XlsxXmlNormalizationHelpers.RemoveUnknownAttributes(selection, SelectionAttributes);
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(selection, "pane", value => XlsxXmlNormalizationHelpers.NormalizeToken(value, ValidPaneValues));
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(selection, "activeCell", NormalizeCellReference);
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(selection, "activeCellId", XlsxXmlNormalizationHelpers.NormalizeUnsignedIntOrNull);
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(selection, "sqref", XlsxSqrefParser.NormalizeSelectionReferenceList);
        return changed;
    }

    private static string? NormalizeCellReference(string? value)
    {
        var trimmed = value?.Trim();
        return trimmed is not null && CellAddress.TryParse(trimmed, SheetId.New(), out _)
            ? trimmed
            : null;
    }

    private static string? NormalizeDouble(string? value)
    {
        var trimmed = value?.Trim();
        if (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            !double.IsFinite(parsed))
        {
            return null;
        }

        return XlsxNumberFormatting.ToXmlString(parsed);
    }

}
