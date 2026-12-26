using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static class XlsxWorksheetLayoutMetadataReader
{
    public static NativeXmlPreserveBag? ReadWorksheetDimensionMetadata(XElement? dimension)
        => ReadMetadata(
            dimension,
            "dimension",
            attribute => !string.Equals(attribute.Name.LocalName, "ref", StringComparison.Ordinal));

    public static NativeXmlPreserveBag? ReadWorksheetSheetPropertiesMetadata(XElement? sheetProperties)
        => ReadMetadata(sheetProperties, "sheetPr", IsPreservableSheetPropertiesAttribute);

    private static NativeXmlPreserveBag? ReadMetadata(
        XElement? element,
        string bagName,
        Func<XAttribute, bool> shouldPreserveAttribute,
        Func<XElement, bool>? shouldPreserveChild = null)
    {
        if (element is null)
            return null;

        var attrs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration || !shouldPreserveAttribute(attribute))
                continue;

            attrs[attribute.Name.ToString()] = attribute.Value;
        }

        var children = shouldPreserveChild is null
            ? null
            : element.Elements()
                .Where(shouldPreserveChild)
                .Select(child => child.ToString(SaveOptions.DisableFormatting))
                .ToList();

        var serialized = XmlNativeBagSerializer.Serialize(attrs, children);
        if (serialized is null)
            return null;

        var bag = new NativeXmlPreserveBag();
        bag.Set(bagName, serialized);
        return bag;
    }

    private static bool IsModeledSheetPropertiesAttribute(string name) =>
        name is "codeName";

    private static bool IsPreservableSheetPropertiesAttribute(XAttribute attribute) =>
        attribute.Name.NamespaceName.Length == 0 &&
        !IsModeledSheetPropertiesAttribute(attribute.Name.LocalName) &&
        attribute.Name.LocalName is "syncHorizontal" or
            "syncVertical" or
            "syncRef" or
            "transitionEvaluation" or
            "transitionEntry" or
            "published" or
            "filterMode" or
            "enableFormatConditionsCalculation";

    // Internal bookkeeping key (NOT a real OOXML attribute name) used to stash the view mode this
    // sheetView was actually loaded with, alongside -- but independent of -- the "sheetView" residual-
    // XML entry above. "view" itself is excluded from that residual entry (IsModeledPrimaryViewAttribute)
    // because it is modeled directly onto Sheet.ViewMode, which is then free to change during the
    // session; XlsxWorksheetPrimaryViewMetadataWriter.RefreshPerViewModeZoom needs the ORIGINAL loaded
    // mode (distinct from the live, possibly-since-changed Sheet.ViewMode) to tell a genuine same-mode
    // zoom change from a value merely inherited by switching modes. This entry is never applied back
    // onto live XML (nothing iterates unfiltered bag keys as attribute names) and is not round-tripped
    // through native JSON (NativeJsonAdapter's From/ToWorksheetPrimaryViewMetadata only ever read/write
    // the fixed "sheetView" key), so it is purely a same-process, XLSX-load-time signal.
    internal const string LoadedViewModeBagKey = "loadedViewMode";

    public static NativeXmlPreserveBag? ReadWorksheetPrimaryViewMetadata(XElement? sheetView)
    {
        var bag = ReadMetadata(
            sheetView,
            "sheetView",
            attribute => !IsModeledPrimaryViewAttribute(attribute.Name.LocalName),
            // Pane geometry is modeled, but its independently scrolled origin is not.
            element => element.Name.LocalName != "pane" || element.Attribute("topLeftCell") is not null);

        // Only stash the loaded-mode signal when a bag already exists for some other reason (e.g. a
        // preserved zoomScale<Mode> attribute): the coincidental-zoom-collision bug this enables fixing
        // can only occur when at least one per-view-mode zoom attribute was already captured above, so
        // gating on "bag is not null" costs no real coverage while guaranteeing this addition never
        // flips a plain sheet's PrimaryViewMetadata from null to non-null (which would force the whole
        // metadata-writer pipeline to run for sheets that previously skipped it entirely).
        if (bag is not null && sheetView is not null)
            bag.Set(LoadedViewModeBagKey, sheetView.Attribute("view")?.Value ?? string.Empty);

        return bag;
    }

    // rightToLeft is modeled on Sheet.IsRightToLeft (see XlsxFileAdapter.SheetXmlLayout.cs and
    // XlsxWorksheetViewWriter) but, unlike the other modeled attributes here, it is also kept in
    // PrimaryViewMetadata: XlsxWorksheetPrimaryViewMetadataWriter's write-side allowlist does not
    // exclude it, so round-tripping it through the bag is intentional dual-tracking rather than a
    // gap - tests assert it stays alongside showZeros in the preserved sheetView metadata.
    private static bool IsModeledPrimaryViewAttribute(string name) =>
        name is "workbookViewId" or "view" or "showGridLines" or "showRowColHeaders" or "showRuler" or
            "zoomScale" or "showFormulas" or "topLeftCell";

    public static NativeXmlPreserveBag? ReadWorksheetHeaderFooterMetadata(XElement? headerFooter)
        => ReadMetadata(
            headerFooter,
            "headerFooter",
            attribute => !IsModeledHeaderFooterAttribute(attribute.Name.LocalName),
            element => !IsModeledHeaderFooterElement(element.Name.LocalName));

    private static bool IsModeledHeaderFooterAttribute(string name) =>
        name is "differentOddEven" or "differentFirst" or "scaleWithDoc" or "alignWithMargins";

    private static bool IsModeledHeaderFooterElement(string name) =>
        name is "oddHeader" or "oddFooter" or "evenHeader" or "evenFooter" or "firstHeader" or "firstFooter";

    public static NativeXmlPreserveBag? ReadWorksheetPageMarginsMetadata(XElement? pageMargins)
        => ReadMetadata(
            pageMargins,
            "pageMargins",
            attribute => !IsModeledPageMarginsAttribute(attribute.Name.LocalName),
            element => true);

    private static bool IsModeledPageMarginsAttribute(string name) =>
        name is "left" or "right" or "top" or "bottom" or "header" or "footer";

    public static NativeXmlPreserveBag? ReadWorksheetSheetFormatMetadata(XElement? sheetFormatProperties)
        => ReadMetadata(
            sheetFormatProperties,
            "sheetFormatPr",
            attribute => !IsModeledSheetFormatAttribute(attribute.Name.LocalName),
            element => true);

    private static bool IsModeledSheetFormatAttribute(string name) =>
        name is "defaultColWidth" or "defaultRowHeight";

    public static NativeXmlPreserveBag? ReadWorksheetPrintOptionsMetadata(XElement? printOptions)
        => ReadMetadata(
            printOptions,
            "printOptions",
            attribute => !IsModeledPrintOptionsAttribute(attribute.Name.LocalName),
            element => true);

    private static bool IsModeledPrintOptionsAttribute(string name) =>
        name is "gridLines" or "headings" or "horizontalCentered" or "verticalCentered";

    public static NativeXmlPreserveBag? ReadWorksheetPageSetupMetadata(XElement? pageSetup)
        => ReadMetadata(
            pageSetup,
            "pageSetup",
            attribute => !IsModeledPageSetupAttribute(attribute.Name.LocalName),
            element => true);

    private static bool IsModeledPageSetupAttribute(string name) =>
        name is "paperSize" or "scale" or "firstPageNumber" or "fitToWidth" or "fitToHeight" or
            "pageOrder" or "orientation" or "usePrinterDefaults" or "blackAndWhite" or "draft" or
            "cellComments" or "useFirstPageNumber" or "errors" or "horizontalDpi" or "verticalDpi" or
            "copies";

    public static NativeXmlPreserveBag? ReadWorksheetProtectionMetadata(XElement? protection)
        => ReadMetadata(protection, "sheetProtection", IsPreservableProtectionAttribute);

    // Only the ISO 29500 modern-hash attributes remain opaque native metadata: "sheet"/"password"
    // are modeled directly on Sheet, and every permission boolean (objects/scenarios/formatCells/
    // .../selectUnlockedCells) is now modeled via Sheet.ProtectionPermissions/
    // XlsxSheetProtectionPermissionMapper, so none of them are preserved as raw metadata anymore.
    private static bool IsPreservableProtectionAttribute(XAttribute attribute) =>
        attribute.Name.NamespaceName.Length == 0 &&
        attribute.Name.LocalName is "algorithmName" or "hashValue" or "saltValue" or "spinCount";
}
