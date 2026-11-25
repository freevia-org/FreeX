using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Reattaches cell and row/column XF records to their named base styles on XLSX save.</summary>
internal static class XlsxNamedCellStyleAssociationWriter
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    internal static void Save(
        Stream packageStream,
        Workbook workbook,
        XlsxWorkbookWorksheetPathMap? worksheetPathMap)
    {
        if (worksheetPathMap is null)
            return;

        var namedStyleByStyleId = new Dictionary<StyleId, string>();
        for (var styleIndex = 0; styleIndex < workbook.StyleCount; styleIndex++)
        {
            var name = workbook.GetStyle(new StyleId(styleIndex)).NamedStyleName;
            if (!string.IsNullOrWhiteSpace(name))
                namedStyleByStyleId[new StyleId(styleIndex)] = name;
        }
        if (namedStyleByStyleId.Count == 0)
            return;

        packageStream.Position = 0;
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);
        if (archive.GetEntry("xl/styles.xml") is not { } stylesEntry)
            return;

        var stylesXml = XlsxPackageXmlEditor.LoadXml(stylesEntry);
        var root = stylesXml.Root;
        if (root is null)
            return;

        var cellXfs = root.Element(Ns + "cellXfs");
        var cellStyles = root.Element(Ns + "cellStyles");
        var styleXfs = root.Element(Ns + "cellStyleXfs");
        if (cellXfs is null || cellStyles is null || styleXfs is null)
            return;

        var baseXfByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var namedStyle in cellStyles.Elements(Ns + "cellStyle"))
        {
            var name = namedStyle.Attribute("name")?.Value?.Trim();
            if (string.IsNullOrEmpty(name) ||
                !int.TryParse(namedStyle.Attribute("xfId")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var xfId))
                continue;
            baseXfByName.TryAdd(name, xfId);
        }

        var clonedXfs = new Dictionary<(int SourceXf, string Name), int>();
        var anyWorksheetChanged = false;
        var stylesChanged = false;
        foreach (var sheet in workbook.Sheets)
        {
            var cellBindings = sheet.EnumerateCells()
                .Where(entry => namedStyleByStyleId.ContainsKey(entry.Cell.StyleId))
                .Select(entry => (Reference: entry.Address.ToA1(), entry.Cell.StyleId))
                .ToList();
            var styleOnlyBindings = sheet.GetStyleOnlyEntries()
                .Where(entry => namedStyleByStyleId.ContainsKey(entry.StyleId))
                .Select(entry => (Reference: new CellAddress(sheet.Id, entry.Key.Row, entry.Key.Col).ToA1(), entry.StyleId))
                .ToList();
            var columnBindings = sheet.ColumnStyles
                .Where(entry => namedStyleByStyleId.ContainsKey(entry.Value))
                .ToList();
            var rowBindings = sheet.RowStyles
                .Where(entry => namedStyleByStyleId.ContainsKey(entry.Value))
                .ToList();
            if (cellBindings.Count == 0 && styleOnlyBindings.Count == 0 && columnBindings.Count == 0 && rowBindings.Count == 0)
                continue;

            if (!worksheetPathMap.SheetPathsByName.TryGetValue(sheet.Name, out var worksheetPath) ||
                archive.GetEntry(worksheetPath) is not { } worksheetEntry)
                continue;

            var worksheetXml = XlsxPackageXmlEditor.LoadXml(worksheetEntry);
            var worksheetRoot = worksheetXml.Root;
            if (worksheetRoot is null)
                continue;

            var cellByReference = worksheetRoot.Descendants(Ns + "c")
                .Where(cell => cell.Attribute("r") is not null)
                .ToDictionary(cell => cell.Attribute("r")!.Value, StringComparer.OrdinalIgnoreCase);
            var changed = false;

            foreach (var binding in cellBindings)
            {
                if (cellByReference.TryGetValue(binding.Reference, out var element))
                    changed |= SetNamedStyle(element, "s", binding.StyleId);
            }

            foreach (var binding in styleOnlyBindings)
            {
                if (cellByReference.TryGetValue(binding.Reference, out var element))
                    changed |= SetNamedStyle(element, "s", binding.StyleId);
            }

            foreach (var (column, styleId) in columnBindings.OrderBy(entry => entry.Key))
                changed |= SetNamedStyleForColumn(worksheetRoot, column, styleId);

            foreach (var (row, styleId) in rowBindings)
            {
                var sheetData = worksheetRoot.Element(Ns + "sheetData");
                if (sheetData is null)
                    continue;

                var rowElement = sheetData.Elements(Ns + "row")
                    .FirstOrDefault(element =>
                        uint.TryParse(element.Attribute("r")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var rowNumber) &&
                        rowNumber == row);
                if (rowElement is null)
                {
                    rowElement = new XElement(Ns + "row", new XAttribute("r", row.ToString(CultureInfo.InvariantCulture)));
                    var nextRow = sheetData.Elements(Ns + "row")
                        .FirstOrDefault(element =>
                            uint.TryParse(element.Attribute("r")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var rowNumber) &&
                            rowNumber > row);
                    if (nextRow is null)
                        sheetData.Add(rowElement);
                    else
                        nextRow.AddBeforeSelf(rowElement);
                    changed = true;
                }

                if (SetNamedStyle(rowElement, "s", styleId))
                    changed = true;
                if (rowElement.Attribute("customFormat")?.Value != "1")
                {
                    rowElement.SetAttributeValue("customFormat", "1");
                    changed = true;
                }
            }

            if (changed)
            {
                XlsxPackageXmlEditor.ReplaceXml(archive, worksheetPath, worksheetXml);
                anyWorksheetChanged = true;
            }
        }

        if (!anyWorksheetChanged && !stylesChanged)
            return;

        cellXfs.SetAttributeValue("count", cellXfs.Elements(Ns + "xf").Count().ToString(CultureInfo.InvariantCulture));
        styleXfs.SetAttributeValue(
            "count",
            styleXfs.Elements(Ns + "xf").Count().ToString(CultureInfo.InvariantCulture));
        cellStyles.SetAttributeValue("count", cellStyles.Elements(Ns + "cellStyle").Count().ToString(CultureInfo.InvariantCulture));
        XlsxPackageXmlEditor.ReplaceXml(archive, "xl/styles.xml", stylesXml);

        bool SetNamedStyle(XElement target, string attributeName, StyleId styleId)
        {
            if (styleId.Value < 0 || styleId.Value >= workbook.StyleCount)
                return false;

            if (!namedStyleByStyleId.TryGetValue(styleId, out var namedStyleName))
                return false;

            var sourceText = target.Attribute(attributeName)?.Value;
            var sourceXfId = int.TryParse(sourceText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedSourceXfId)
                ? parsedSourceXfId
                : 0;
            var sourceXf = cellXfs.Elements(Ns + "xf").ElementAtOrDefault(sourceXfId);
            if (sourceXf is null)
                return false;

            if (!baseXfByName.TryGetValue(namedStyleName, out var baseXfId))
            {
                var baseXf = new XElement(sourceXf);
                baseXf.Attribute("xfId")?.Remove();
                styleXfs.Add(baseXf);
                baseXfId = styleXfs.Elements(Ns + "xf").Count() - 1;
                var namedStyleRecord = new XElement(
                    Ns + "cellStyle",
                    new XAttribute("name", namedStyleName),
                    new XAttribute("xfId", baseXfId.ToString(CultureInfo.InvariantCulture)));
                if (XlsxNamedCellStyleCodec.TryGetBuiltInStyleId(namedStyleName, out var builtInId))
                    namedStyleRecord.SetAttributeValue("builtinId", builtInId.ToString(CultureInfo.InvariantCulture));
                cellStyles.Add(namedStyleRecord);
                baseXfByName[namedStyleName] = baseXfId;
                stylesChanged = true;
            }

            if (int.TryParse(sourceXf.Attribute("xfId")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var currentBaseXfId) &&
                currentBaseXfId == baseXfId)
            {
                if (sourceText is null)
                {
                    target.SetAttributeValue(attributeName, sourceXfId.ToString(CultureInfo.InvariantCulture));
                    return true;
                }

                return false;
            }

            var key = (sourceXfId, namedStyleName);
            if (!clonedXfs.TryGetValue(key, out var targetXfId))
            {
                var clone = new XElement(sourceXf);
                clone.SetAttributeValue("xfId", baseXfId.ToString(CultureInfo.InvariantCulture));
                cellXfs.Add(clone);
                targetXfId = cellXfs.Elements(Ns + "xf").Count() - 1;
                clonedXfs[key] = targetXfId;
                stylesChanged = true;
            }

            target.SetAttributeValue(attributeName, targetXfId.ToString(CultureInfo.InvariantCulture));
            return true;
        }

        bool SetNamedStyleForColumn(XElement worksheetRoot, uint column, StyleId styleId)
        {
            var cols = worksheetRoot.Element(Ns + "cols");
            if (cols is null)
            {
                cols = new XElement(Ns + "cols");
                var sheetData = worksheetRoot.Element(Ns + "sheetData");
                if (sheetData is null)
                    worksheetRoot.Add(cols);
                else
                    sheetData.AddBeforeSelf(cols);
            }

            var sourceColumn = cols.Elements(Ns + "col")
                .FirstOrDefault(element =>
                    uint.TryParse(element.Attribute("min")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var min) &&
                    uint.TryParse(element.Attribute("max")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var max) &&
                    column >= min && column <= max);
            if (sourceColumn is null)
            {
                var newColumn = new XElement(
                    Ns + "col",
                    new XAttribute("min", column.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("max", column.ToString(CultureInfo.InvariantCulture)));
                if (!SetNamedStyle(newColumn, "style", styleId))
                    return false;
                var nextColumn = cols.Elements(Ns + "col")
                    .FirstOrDefault(element =>
                        uint.TryParse(element.Attribute("min")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var min) &&
                        min > column);
                if (nextColumn is null)
                    cols.Add(newColumn);
                else
                    nextColumn.AddBeforeSelf(newColumn);
                return true;
            }

            var minColumn = uint.Parse(sourceColumn.Attribute("min")!.Value, CultureInfo.InvariantCulture);
            var maxColumn = uint.Parse(sourceColumn.Attribute("max")!.Value, CultureInfo.InvariantCulture);
            var targetColumn = minColumn == column && maxColumn == column
                ? sourceColumn
                : new XElement(sourceColumn);
            var styleChanged = SetNamedStyle(targetColumn, "style", styleId);
            if (!styleChanged)
                return false;
            if (ReferenceEquals(sourceColumn, targetColumn))
                return true;

            var replacement = new List<XElement>(3);
            if (minColumn < column)
            {
                var before = new XElement(sourceColumn);
                before.SetAttributeValue("max", (column - 1).ToString(CultureInfo.InvariantCulture));
                replacement.Add(before);
            }
            targetColumn.SetAttributeValue("min", column.ToString(CultureInfo.InvariantCulture));
            targetColumn.SetAttributeValue("max", column.ToString(CultureInfo.InvariantCulture));
            replacement.Add(targetColumn);
            if (column < maxColumn)
            {
                var after = new XElement(sourceColumn);
                after.SetAttributeValue("min", (column + 1).ToString(CultureInfo.InvariantCulture));
                replacement.Add(after);
            }

            sourceColumn.ReplaceWith(replacement);
            return true;
        }
    }
}
