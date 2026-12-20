using System.Globalization;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Writes modeled gradients to distinct XFs without changing shared solid placeholders.</summary>
internal static class XlsxCellGradientStyleRewriter
{
    public static void Save(
        Stream package,
        Workbook workbook,
        Func<XlsxWorkbookWorksheetPathMap?> getPathMap,
        Func<XDocument?> readSourceStyles)
    {
        var gradients = new Dictionary<StyleId, CellGradientFill?>();
        CellGradientFill? Gradient(StyleId id)
        {
            if (!gradients.TryGetValue(id, out var gradient))
            {
                gradient = workbook.GetStyle(id).GradientFill;
                if (gradient is not { Stops.Count: >= 2 } ||
                    gradient.Stops.Any(stop => !double.IsFinite(stop.Position) || stop.Position is < 0 or > 1) ||
                    !double.IsFinite(gradient.Degree) || !double.IsFinite(gradient.Left) ||
                    !double.IsFinite(gradient.Right) || !double.IsFinite(gradient.Top) || !double.IsFinite(gradient.Bottom))
                    gradient = null;
                gradients.Add(id, gradient);
            }
            return gradient;
        }

        // Most workbooks have no gradients. Avoid opening or rewriting the package in that case.
        var sheets = new List<Sheet>();
        foreach (var sheet in workbook.Sheets)
        {
            if (sheet.GetOccupiedCellMap().Values.Any(cell => Gradient(cell.StyleId) is not null) ||
                sheet.GetStyleOnlyEntries().Any(entry => Gradient(entry.StyleId) is not null) ||
                sheet.RowStyles.Values.Any(id => Gradient(id) is not null) ||
                sheet.ColumnStyles.Values.Any(id => Gradient(id) is not null))
                sheets.Add(sheet);
        }
        if (sheets.Count == 0 || getPathMap() is not { } paths)
            return;

        var sourceGradients = ReadSourceGradients(readSourceStyles(), workbook);
        package.Position = 0;
        using var session = new XlsxWorksheetXmlEditSession(package, paths);
        var stylesEntry = session.Archive.GetEntry("xl/styles.xml");
        if (stylesEntry is null)
            return;
        var styles = XlsxPackageXmlEditor.LoadXml(stylesEntry);
        if (styles.Root is not { } root)
            return;
        var ns = root.Name.Namespace;
        var fills = root.Element(ns + "fills");
        var xfs = root.Element(ns + "cellXfs");
        if (fills is null || xfs is null)
            return;

        var xfList = xfs.Elements(ns + "xf").ToList();
        var fillIndexes = new Dictionary<CellGradientFill, int>();
        var xfIndexes = new Dictionary<(int Base, CellGradientFill Gradient), int>();
        var stylesChanged = false;
        int GradientXf(string? baseIndex, CellGradientFill gradient)
        {
            var index = int.TryParse(baseIndex, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            if (index < 0 || index >= xfList.Count)
                return index;
            if (xfIndexes.TryGetValue((index, gradient), out var existing))
                return existing;
            if (!fillIndexes.TryGetValue(gradient, out var fillIndex))
            {
                fillIndex = fills.Elements(ns + "fill").Count();
                var gradientXml = sourceGradients.TryGetValue(gradient, out var source)
                    ? new XElement(source)
                    : WriteGradient(gradient, ns);
                fills.Add(new XElement(ns + "fill", gradientXml));
                fillIndexes.Add(gradient, fillIndex);
            }
            var xf = new XElement(xfList[index]);
            xf.SetAttributeValue("fillId", fillIndex);
            xf.SetAttributeValue("applyFill", "1");
            var newIndex = xfList.Count;
            xfs.Add(xf);
            xfList.Add(xf);
            xfIndexes.Add((index, gradient), newIndex);
            stylesChanged = true;
            return newIndex;
        }

        foreach (var sheet in sheets)
        {
            if (!session.TryGetWorksheet(sheet, out var edit))
                continue;
            var sheetNs = edit.Root.Name.Namespace;
            var cells = new Dictionary<(uint Row, uint Col), CellGradientFill>();
            foreach (var (address, cell) in sheet.GetOccupiedCellMap())
                if (Gradient(cell.StyleId) is { } gradient)
                    cells[address] = gradient;
            foreach (var (address, id) in sheet.GetStyleOnlyEntries())
                if (!cells.ContainsKey(address) && Gradient(id) is { } gradient)
                    cells[address] = gradient;

            var changed = false;
            foreach (var row in edit.Root.Element(sheetNs + "sheetData")?.Elements(sheetNs + "row") ?? [])
            {
                if (uint.TryParse(row.Attribute("r")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var rowNumber) &&
                    sheet.RowStyles.TryGetValue(rowNumber, out var rowStyle) && Gradient(rowStyle) is { } rowGradient)
                {
                    row.SetAttributeValue("s", GradientXf(row.Attribute("s")?.Value, rowGradient));
                    row.SetAttributeValue("customFormat", "1");
                    changed = true;
                }
                foreach (var cell in row.Elements(sheetNs + "c"))
                {
                    if (cell.Attribute("r")?.Value is { } reference &&
                        CellAddress.TryParse(reference, sheet.Id, out var address) &&
                        cells.TryGetValue((address.Row, address.Col), out var gradient))
                    {
                        cell.SetAttributeValue("s", GradientXf(cell.Attribute("s")?.Value, gradient));
                        changed = true;
                    }
                }
            }

            // ClosedXML can coalesce adjacent columns with the same placeholder style. Split
            // those spans at authored gradient columns so neighboring columns remain unchanged.
            var gradientColumns = sheet.ColumnStyles
                .Select(pair => (Column: pair.Key, Gradient: Gradient(pair.Value)))
                .Where(pair => pair.Gradient is not null)
                .OrderBy(pair => pair.Column).ToArray();
            foreach (var col in (edit.Root.Element(sheetNs + "cols")?.Elements(sheetNs + "col") ?? []).ToArray())
            {
                if (!uint.TryParse(col.Attribute("min")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var min) ||
                    !uint.TryParse(col.Attribute("max")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var max))
                    continue;
                var targets = gradientColumns.Where(pair => pair.Column >= min && pair.Column <= max).ToArray();
                if (targets.Length == 0)
                    continue;
                var parts = new List<XElement>();
                var next = min;
                foreach (var (column, gradient) in targets)
                {
                    if (next < column)
                        parts.Add(ColumnPart(col, next, column - 1));
                    var part = ColumnPart(col, column, column);
                    part.SetAttributeValue("style", GradientXf(col.Attribute("style")?.Value, gradient!));
                    parts.Add(part);
                    next = column + 1;
                }
                if (next <= max)
                    parts.Add(ColumnPart(col, next, max));
                col.ReplaceWith(parts);
                changed = true;
            }
            if (changed)
                session.MarkDirty(edit);
        }
        if (stylesChanged)
        {
            fills.SetAttributeValue("count", fills.Elements(ns + "fill").Count());
            xfs.SetAttributeValue("count", xfList.Count);
            XlsxPackageXmlEditor.ReplaceXml(session.Archive, "xl/styles.xml", styles);
        }
    }

    private static XElement ColumnPart(XElement original, uint min, uint max)
    {
        var part = new XElement(original);
        part.SetAttributeValue("min", min);
        part.SetAttributeValue("max", max);
        return part;
    }

    private static Dictionary<CellGradientFill, XElement> ReadSourceGradients(XDocument? source, Workbook workbook)
    {
        var result = new Dictionary<CellGradientFill, XElement>();
        if (source?.Root is not { } root)
            return result;
        var ns = root.Name.Namespace;
        var fills = root.Element(ns + "fills")?.Elements(ns + "fill").ToArray() ?? [];
        var xfs = root.Element(ns + "cellXfs")?.Elements(ns + "xf").ToArray() ?? [];
        var gradients = XlsxCellGradientFillReader.Read(source, workbook.Theme, workbook.IndexedColors);
        for (var i = 0; i < xfs.Length; i++)
        {
            if (gradients.TryGet(i, out var gradient) && gradient is not null &&
                int.TryParse(xfs[i].Attribute("fillId")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var fillId) &&
                fillId >= 0 && fillId < fills.Length && fills[fillId].Element(ns + "gradientFill") is { } xml)
                result.TryAdd(gradient, xml);
        }
        return result;
    }

    private static XElement WriteGradient(CellGradientFill gradient, XNamespace ns)
    {
        static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        var xml = new XElement(ns + "gradientFill");
        if (gradient.Type == CellGradientFillType.Path)
        {
            xml.Add(new XAttribute("type", "path"),
                new XAttribute("left", Number(gradient.Left)), new XAttribute("right", Number(gradient.Right)),
                new XAttribute("top", Number(gradient.Top)), new XAttribute("bottom", Number(gradient.Bottom)));
        }
        else
            xml.Add(new XAttribute("degree", Number(gradient.Degree)));
        foreach (var stop in gradient.Stops)
            xml.Add(new XElement(ns + "stop", new XAttribute("position", Number(stop.Position)),
                new XElement(ns + "color", new XAttribute("rgb", $"FF{stop.Color.R:X2}{stop.Color.G:X2}{stop.Color.B:X2}"))));
        return xml;
    }
}
