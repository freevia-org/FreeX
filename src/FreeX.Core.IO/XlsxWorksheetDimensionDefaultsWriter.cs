using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static class XlsxWorksheetDimensionDefaultsWriter
{
    public static bool HasNonDefaultDimensions(Sheet sheet) =>
        IsNonDefaultColumnWidth(sheet.DefaultColumnWidth) ||
        IsNonDefaultRowHeight(sheet.DefaultRowHeight) ||
        sheet.SheetFormatMetadata is not null ||
        sheet.RowOutlineLevels.Count > 0 ||
        sheet.ColOutlineLevels.Count > 0 ||
        sheet.AutoFitRowHeights.Count > 0;

    private static bool HasSheetFormatChanges(Sheet sheet) =>
        IsNonDefaultColumnWidth(sheet.DefaultColumnWidth) ||
        IsNonDefaultRowHeight(sheet.DefaultRowHeight) ||
        sheet.SheetFormatMetadata is not null ||
        sheet.RowOutlineLevels.Count > 0 ||
        sheet.ColOutlineLevels.Count > 0;

    // A row fitted to its content (Sheet.AutoFitRowHeights) is saved as Excel saves one, ht without
    // customHeight, so Excel keeps fitting it. A row from a loaded .xlsx already is (the metadata
    // preserver, which needs the customHeight FreeX wrote to tell an unchanged height); this covers
    // one from any other source, such as .xls or FreeX's own format.
    private static bool WriteFittedRows(XElement root, XNamespace workbookNs, Sheet sheet)
    {
        var changed = false;
        foreach (var row in root.Element(workbookNs + "sheetData")?.Elements(workbookNs + "row") ?? [])
        {
            if (row.Attribute("customHeight") is { } customHeight &&
                row.Attribute("ht") is not null &&
                uint.TryParse(row.Attribute("r")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) &&
                sheet.AutoFitRowHeights.Contains(number) &&
                !sheet.LoadedRowNumbers.ContainsKey(number))
            {
                customHeight.Remove();
                changed = true;
            }
        }
        return changed;
    }

    public static void Save(Stream packageStream, Workbook workbook)
    {
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);
        Save(archive, workbook, XlsxWorkbookWorksheetPathMap.TryCreate(archive));
    }

    public static void Save(Stream packageStream, Workbook workbook, XlsxWorkbookWorksheetPathMap? worksheetPathMap)
    {
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);
        Save(archive, workbook, worksheetPathMap);
    }

    private static void Save(ZipArchive archive, Workbook workbook, XlsxWorkbookWorksheetPathMap? worksheetPathMap)
    {
        var workbookEntry = archive.GetEntry("xl/workbook.xml");
        if (workbookEntry is null || worksheetPathMap is null)
            return;

        XNamespace workbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        foreach (var sheet in workbook.Sheets.Where(HasNonDefaultDimensions))
        {
            if (!worksheetPathMap.SheetPathsByName.TryGetValue(sheet.Name, out var worksheetPath))
                continue;

            var worksheetEntry = archive.GetEntry(worksheetPath);
            if (worksheetEntry is null)
                continue;

            var worksheetXml = XlsxPackageXmlEditor.LoadXml(worksheetEntry);
            var root = worksheetXml.Root;
            if (root is null)
                continue;

            var changed = WriteFittedRows(root, workbookNs, sheet);
            if (!HasSheetFormatChanges(sheet))
            {
                if (changed)
                    XlsxPackageXmlEditor.ReplaceXml(archive, worksheetPath, worksheetXml);
                continue;
            }

            var sheetFormat = root.Element(workbookNs + "sheetFormatPr");
            if (sheetFormat is null)
            {
                sheetFormat = new XElement(workbookNs + "sheetFormatPr");
                root.AddFirst(sheetFormat);
                changed = true;
            }

            // A default a whole number of characters gives (one from an .xls DEFCOLWIDTH, say) is
            // written as that number, baseColWidth, which Excel widens as it does DEFCOLWIDTH. As
            // defaultColWidth, Excel sizes it by its own font metrics: 10.71 showed as 63pt, not 60.
            if (IsNonDefaultColumnWidth(sheet.DefaultColumnWidth) &&
                LegacyXlsFileAdapter.WholeDefaultColumnWidth(sheet.DefaultColumnWidth) is { } baseWidth &&
                sheetFormat.Attribute("defaultColWidth") is null)
            {
                changed |= XlsxXmlNormalizationHelpers.SetAttributeIfChanged(
                    sheetFormat, "baseColWidth", baseWidth.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            else if (IsNonDefaultColumnWidth(sheet.DefaultColumnWidth))
                changed |= XlsxXmlNormalizationHelpers.SetAttributeIfChanged(
                    sheetFormat,
                    "defaultColWidth",
                    FormatDouble(ExcelColumnWidthConverter.ColumnWidthToFileWidth(sheet.DefaultColumnWidth)));

            var isNonDefaultRowHeight = IsNonDefaultRowHeight(sheet.DefaultRowHeight);
            if (isNonDefaultRowHeight && TryGetUnchangedSourceDefaultRowHeight(sheet) is { } sourcePoints)
            {
                changed |= XlsxXmlNormalizationHelpers.SetAttributeIfChanged(
                    sheetFormat,
                    "defaultRowHeight",
                    FormatDouble(sourcePoints));
                // customHeight comes back from the file's own attributes below, if it had one.
                if (sheetFormat.Attribute("customHeight") is { } staleCustomHeight)
                {
                    staleCustomHeight.Remove();
                    changed = true;
                }
                isNonDefaultRowHeight = false;
            }
            else if (isNonDefaultRowHeight)
            {
                changed |= XlsxXmlNormalizationHelpers.SetAttributeIfChanged(
                    sheetFormat,
                    "defaultRowHeight",
                    FormatDouble(sheet.DefaultRowHeight * (72.0 / 96.0)));
                changed |= XlsxXmlNormalizationHelpers.SetAttributeIfChanged(
                    sheetFormat,
                    "customHeight",
                    "1");
            }

            changed |= ApplyNativeSheetFormatMetadata(sheetFormat, sheet.SheetFormatMetadata, isNonDefaultRowHeight);

            // Excel records the deepest row and column outline levels here and sizes the outline
            // gutter from them; ClosedXML writes the column level but not the row level.
            if (sheet.RowOutlineLevels.Count > 0)
                changed |= XlsxXmlNormalizationHelpers.SetAttributeIfChanged(
                    sheetFormat,
                    "outlineLevelRow",
                    sheet.RowOutlineLevels.Values.Max().ToString(CultureInfo.InvariantCulture));
            if (sheet.ColOutlineLevels.Count > 0)
                changed |= XlsxXmlNormalizationHelpers.SetAttributeIfChanged(
                    sheetFormat,
                    "outlineLevelCol",
                    sheet.ColOutlineLevels.Values.Max().ToString(CultureInfo.InvariantCulture));

            if (changed)
                XlsxPackageXmlEditor.ReplaceXml(archive, worksheetPath, worksheetXml);
        }
    }

    private static readonly IReadOnlyCollection<string> ModeledSheetFormatAttributes =
        ["defaultColWidth", "defaultRowHeight"];

    // When we've just written a live customHeight="1" for a genuinely new DefaultRowHeight, the bag's
    // stale customHeight (captured from the source file before the edit) must not be reapplied on top of it.
    private static readonly IReadOnlyCollection<string> ModeledSheetFormatAttributesWithCustomHeight =
        ["defaultColWidth", "defaultRowHeight", "customHeight"];

    private static bool ApplyNativeSheetFormatMetadata(
        XElement sheetFormat,
        NativeXmlPreserveBag? metadata,
        bool excludeCustomHeight)
    {
        if (metadata is null)
            return false;

        var modeledAttributes = excludeCustomHeight
            ? ModeledSheetFormatAttributesWithCustomHeight
            : ModeledSheetFormatAttributes;
        return XmlNativeBagSerializer.ApplyToElement(sheetFormat, metadata.Get("sheetFormatPr"), modeledAttributes);
    }

    /// <summary>
    /// Excel's own default row height for an 11pt Calibri/Aptos Narrow sheet is 14.5pt, which the
    /// load snaps to 19 whole pixels. Saving that back as a custom 14.25pt would shrink every row
    /// and stop them auto-fitting, so 19px goes back out as Excel's natural 14.5pt, not custom.
    /// </summary>
    private static double? TryGetUnchangedSourceDefaultRowHeight(Sheet sheet)
    {
        var attributes = XmlNativeBagSerializer.Deserialize(sheet.SheetFormatMetadata?.Get("sheetFormatPr")).NativeAttributes;
        if (attributes.TryGetValue("customHeight", out var customHeight) && customHeight is "1" or "true")
            return null;

        if (Math.Abs(sheet.DefaultRowHeight - Math.Round(14.5 * (96.0 / 72.0), MidpointRounding.AwayFromZero)) < 0.01)
            return 14.5;

        // Excel's natural height for another Normal style font (12.5pt for Arial 10 here):
        // keep the value it wrote while the default is unchanged, not a custom whole-pixel height.
        return XlsxLoadedSheetLayout.TryGetNaturalDefaultRowHeight(sheet);
    }

    private static bool IsNonDefaultColumnWidth(double value) =>
        double.IsFinite(value) && value > 0 && Math.Abs(value - 8.43) >= 0.01;

    private static bool IsNonDefaultRowHeight(double value) =>
        double.IsFinite(value) && value > 0 && Math.Abs(value - 20.0) >= 0.01;

    private static string FormatDouble(double value) =>
        value.ToString("0.########", CultureInfo.InvariantCulture);

}
