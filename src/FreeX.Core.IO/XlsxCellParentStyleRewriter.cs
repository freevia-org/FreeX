using System.Globalization;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Links each saved cell to the named cell style it is based on (<see cref="CellStyle.ParentStyleName"/>)
/// by pointing its <c>cellXfs</c> entry's <c>xfId</c> at that style. ClosedXML has no notion of named
/// styles and bases every xf on Normal, so a re-saved Hyperlink, Good or custom-styled cell otherwise
/// reopens in Excel as plain Normal with the same formatting.
/// </summary>
internal static class XlsxCellParentStyleRewriter
{
    // ECMA-376 Part 1, 18.8.7 (cellStyle builtinId).
    private static readonly Dictionary<string, int> BuiltInStyleIds = CreateBuiltInStyleIds();

    private static Dictionary<string, int> CreateBuiltInStyleIds()
    {
        var ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Normal"] = 0, ["Comma"] = 3, ["Currency"] = 4, ["Percent"] = 5, ["Comma [0]"] = 6,
            ["Currency [0]"] = 7, ["Hyperlink"] = 8, ["Followed Hyperlink"] = 9, ["Note"] = 10,
            ["Warning Text"] = 11, ["Title"] = 15, ["Heading 1"] = 16, ["Heading 2"] = 17,
            ["Heading 3"] = 18, ["Heading 4"] = 19, ["Input"] = 20, ["Output"] = 21, ["Calculation"] = 22,
            ["Check Cell"] = 23, ["Linked Cell"] = 24, ["Total"] = 25, ["Good"] = 26, ["Bad"] = 27,
            ["Neutral"] = 28, ["Explanatory Text"] = 53,
        };
        for (var accent = 1; accent <= 6; accent++)
        {
            var first = 29 + (accent - 1) * 4;
            ids[$"Accent{accent}"] = first;
            ids[$"20% - Accent{accent}"] = first + 1;
            ids[$"40% - Accent{accent}"] = first + 2;
            ids[$"60% - Accent{accent}"] = first + 3;
        }
        return ids;
    }

    public static void Save(Stream package, Workbook workbook, Func<XlsxWorkbookWorksheetPathMap?> getPathMap)
    {
        var names = new Dictionary<StyleId, string?>();
        string? Name(StyleId id)
        {
            if (!names.TryGetValue(id, out var name))
            {
                name = workbook.GetStyle(id).ParentStyleName;
                names.Add(id, name);
            }
            return name;
        }

        var sheets = workbook.Sheets
            .Where(sheet => sheet.GetOccupiedCellMap().Values.Any(cell => Name(cell.StyleId) is not null) ||
                            sheet.GetStyleOnlyEntries().Any(entry => Name(entry.StyleId) is not null))
            .ToList();
        if (sheets.Count == 0 || getPathMap() is not { } paths)
            return;

        package.Position = 0;
        using var session = new XlsxWorksheetXmlEditSession(package, paths);
        if (session.Archive.GetEntry("xl/styles.xml") is not { } stylesEntry)
            return;
        var styles = XlsxPackageXmlEditor.LoadXml(stylesEntry);
        if (styles.Root is not { } root)
            return;
        var ns = root.Name.Namespace;
        var xfs = root.Element(ns + "cellXfs");
        var styleXfs = root.Element(ns + "cellStyleXfs");
        var cellStyles = root.Element(ns + "cellStyles");
        if (xfs is null || styleXfs is null || cellStyles is null)
            return;
        var styleXfCount = styleXfs.Elements(ns + "xf").Count();

        var styleXfIdsByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cellStyle in cellStyles.Elements(ns + "cellStyle"))
        {
            if (cellStyle.Attribute("name")?.Value?.Trim() is { Length: > 0 } name &&
                int.TryParse(cellStyle.Attribute("xfId")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var xfId) &&
                xfId < styleXfCount)
            {
                styleXfIdsByName.TryAdd(name, xfId.ToString(CultureInfo.InvariantCulture));
            }
        }
        var xfList = xfs.Elements(ns + "xf").ToList();
        var linked = new Dictionary<(int Base, string XfId), int>();
        var stylesChanged = false;
        int? LinkedXf(string? baseIndex, string styleName)
        {
            var index = int.TryParse(baseIndex, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            if (index < 0 || index >= xfList.Count)
                return null;
            if (!styleXfIdsByName.TryGetValue(styleName, out var styleXfId))
            {
                // A style the file does not define yet (the workbook's styles were not loaded from
                // it): define it from this cell's formatting so the link has something to point at.
                var styleXf = new XElement(xfList[index]);
                styleXf.SetAttributeValue("xfId", null);
                styleXfs.Add(styleXf);
                styleXfId = (styleXfCount++).ToString(CultureInfo.InvariantCulture);
                var cellStyle = new XElement(ns + "cellStyle",
                    new XAttribute("name", styleName),
                    new XAttribute("xfId", styleXfId));
                if (BuiltInStyleIds.TryGetValue(styleName, out var builtinId))
                    cellStyle.Add(new XAttribute("builtinId", builtinId));
                cellStyles.Add(cellStyle);
                styleXfIdsByName.Add(styleName, styleXfId);
                stylesChanged = true;
            }
            if ((string?)xfList[index].Attribute("xfId") == styleXfId)
                return index;
            if (linked.TryGetValue((index, styleXfId), out var existing))
                return existing;

            var xf = new XElement(xfList[index]);
            xf.SetAttributeValue("xfId", styleXfId);
            var newIndex = xfList.Count;
            xfs.Add(xf);
            xfList.Add(xf);
            linked.Add((index, styleXfId), newIndex);
            stylesChanged = true;
            return newIndex;
        }

        foreach (var sheet in sheets)
        {
            if (!session.TryGetWorksheet(sheet, out var edit))
                continue;
            var sheetNs = edit.Root.Name.Namespace;
            var cellNames = new Dictionary<(uint Row, uint Col), string>();
            foreach (var (address, cell) in sheet.GetOccupiedCellMap())
                if (Name(cell.StyleId) is { } name)
                    cellNames[address] = name;
            foreach (var (address, id) in sheet.GetStyleOnlyEntries())
                if (!cellNames.ContainsKey(address) && Name(id) is { } name)
                    cellNames[address] = name;

            var changed = false;
            foreach (var cell in edit.Root.Element(sheetNs + "sheetData")?.Elements(sheetNs + "row").Elements(sheetNs + "c") ?? [])
            {
                if (cell.Attribute("r")?.Value is { } reference &&
                    CellAddress.TryParse(reference, sheet.Id, out var address) &&
                    cellNames.TryGetValue((address.Row, address.Col), out var name) &&
                    LinkedXf(cell.Attribute("s")?.Value, name) is { } xfIndex &&
                    cell.Attribute("s")?.Value != xfIndex.ToString(CultureInfo.InvariantCulture))
                {
                    cell.SetAttributeValue("s", xfIndex);
                    changed = true;
                }
            }
            if (changed)
                session.MarkDirty(edit);
        }

        if (stylesChanged)
        {
            xfs.SetAttributeValue("count", xfList.Count);
            styleXfs.SetAttributeValue("count", styleXfCount);
            cellStyles.SetAttributeValue("count", cellStyles.Elements(ns + "cellStyle").Count());
            XlsxPackageXmlEditor.ReplaceXml(session.Archive, "xl/styles.xml", styles);
        }
    }
}
