using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Writes a classic conditional format's explicit "off" font toggles (<c>&lt;b val="0"/&gt;</c>,
/// <c>&lt;i val="0"/&gt;</c>, <c>&lt;strike val="0"/&gt;</c>) into its differential style.
/// ClosedXML writes only the toggles that are on, so a rule that turns italic off on an italic cell
/// would lose that and leave the cell italic. Each such rule gets its own copy of its dxf with the
/// toggles added, so no other rule sharing the dxf changes.
/// </summary>
internal static class XlsxConditionalFormatExplicitOffWriter
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static bool HasExplicitOffToggles(Workbook workbook) =>
        workbook.Sheets.Any(sheet => sheet.ConditionalFormats.Any(cf => IsClassic(cf) && HasOffToggle(cf.FormatIfTrue)));

    public static void Save(Stream xlsxStream, Workbook workbook, XlsxWorkbookWorksheetPathMap? worksheetPathMap)
    {
        using var archive = new ZipArchive(xlsxStream, ZipArchiveMode.Update, leaveOpen: true);
        worksheetPathMap ??= XlsxWorkbookWorksheetPathMap.TryCreate(archive);
        var stylesEntry = archive.GetEntry("xl/styles.xml");
        if (worksheetPathMap is null || stylesEntry is null)
            return;

        var stylesXml = XlsxPackageXmlEditor.LoadXml(stylesEntry);
        var dxfs = stylesXml.Root?.Element(Ns + "dxfs");
        if (dxfs is null)
            return;
        var dxfList = dxfs.Elements(Ns + "dxf").ToList();
        var stylesChanged = false;

        foreach (var sheet in workbook.Sheets)
        {
            var rules = sheet.ConditionalFormats.Where(IsClassic).ToList();
            if (!rules.Any(cf => HasOffToggle(cf.FormatIfTrue)) ||
                !worksheetPathMap.SheetPathsByName.TryGetValue(sheet.Name, out var worksheetPath) ||
                archive.GetEntry(worksheetPath) is not { } worksheetEntry)
            {
                continue;
            }

            var worksheetXml = XlsxPackageXmlEditor.LoadXml(worksheetEntry);
            var cfRules = worksheetXml.Root?
                .Elements(Ns + "conditionalFormatting")
                .Elements(Ns + "cfRule")
                .Where(rule => rule.Attribute("type")?.Value is "cellIs" or "expression")
                .ToList() ?? [];

            // ClosedXML writes the classic rules in model order; when it has merged identical rules
            // the counts differ and the rules cannot be paired, so the sheet is left as written.
            if (cfRules.Count != rules.Count)
                continue;

            var sheetChanged = false;
            for (var i = 0; i < rules.Count; i++)
            {
                var style = rules[i].FormatIfTrue;
                if (!HasOffToggle(style) ||
                    !int.TryParse(cfRules[i].Attribute("dxfId")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var dxfId) ||
                    dxfId < 0 || dxfId >= dxfList.Count)
                {
                    continue;
                }

                var copy = new XElement(dxfList[dxfId]);
                var font = copy.Element(Ns + "font");
                if (font is null)
                {
                    font = new XElement(Ns + "font");
                    copy.AddFirst(font);
                }

                var added = AddOff(font, "b", style!.DxfBold, style.Bold) |
                    AddOff(font, "i", style.DxfItalic, style.Italic) |
                    AddOff(font, "strike", style.DxfStrikethrough, style.Strikethrough);
                if (!added)
                    continue;

                dxfs.Add(copy);
                dxfList.Add(copy);
                cfRules[i].SetAttributeValue("dxfId", (dxfList.Count - 1).ToString(CultureInfo.InvariantCulture));
                sheetChanged = true;
                stylesChanged = true;
            }

            if (sheetChanged)
                XlsxPackageXmlEditor.ReplaceXml(archive, worksheetPath, worksheetXml);
        }

        if (!stylesChanged)
            return;
        dxfs.SetAttributeValue("count", dxfList.Count.ToString(CultureInfo.InvariantCulture));
        XlsxPackageXmlEditor.ReplaceXml(archive, "xl/styles.xml", stylesXml);
    }

    private static bool IsClassic(ConditionalFormat cf) =>
        !XlsxAdvancedConditionalFormatMetadata.IsAdvancedConditionalFormat(cf);

    private static bool HasOffToggle(CellStyle? style) =>
        style is not null &&
        ((style.DxfBold == false && !style.Bold) ||
         (style.DxfItalic == false && !style.Italic) ||
         (style.DxfStrikethrough == false && !style.Strikethrough));

    private static bool AddOff(XElement font, string name, bool? explicitValue, bool value)
    {
        if (explicitValue != false || value || font.Element(Ns + name) is not null)
            return false;

        // CT_Font children are a sequence: b, i, strike, condense, extend, outline, shadow, color, sz, u, ...
        var element = new XElement(Ns + name, new XAttribute("val", "0"));
        var order = new[] { "b", "i", "strike" };
        var index = Array.IndexOf(order, name);
        var after = font.Elements().LastOrDefault(e => e.Name.Namespace == Ns && Array.IndexOf(order, e.Name.LocalName) is var p && p >= 0 && p < index);
        if (after is not null)
            after.AddAfterSelf(element);
        else
            font.AddFirst(element);
        return true;
    }
}
