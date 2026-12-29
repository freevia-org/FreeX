using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Opc;
using FreeW.Core.Model;

namespace FreeW.Core.IO;

internal static partial class ChartSeriesValuePreservation
{
    // Shortening a fixed chart range does not delete worksheet cells: they may have other consumers.
    private static bool TryShrinkImportedRanges(Chart chart, PreservedPart part, out PreservedPart updated)
    {
        updated = null!;
        if (chart.Kind is ChartKind.Scatter or ChartKind.Bubble or ChartKind.Combo or ChartKind.Stock
            || chart.CategoryParentLevels.Count != 0 || chart.Categories.Count == 0
            || chart.Series.Count == 0 || chart.Series.Any(s => s.Values.Count != chart.Categories.Count
                || s.Values.Any(v => !double.IsFinite(v)))) return false;
        try
        {
            var xml = Load(part.Bytes);
            if (xml.Root?.Element(C + "externalData")?.Attribute(R + "id") is null) return false;
            var series = xml.Root.Element(C + "chart")?.Element(C + "plotArea")?.Elements()
                .SelectMany(p => p.Elements(C + "ser")).ToArray() ?? [];
            if (series.Length != chart.Series.Count) return false;
            int? oldCount = null;
            for (var i = 0; i < series.Length; i++)
            {
                if (!ShrinkReference(series[i].Element(C + "cat"), chart.Categories.Select(s => new CellValue(null, s)).ToArray(), false)
                    || !ShrinkReference(series[i].Element(C + "val"), chart.Series[i].Values.Select(v => new CellValue(v, null)).ToArray(), true))
                    return false;
            }
            foreach (var pointStyle in xml.Descendants().Where(e => e.Name == C + "dPt" || e.Name == C + "dLbl").ToArray())
                if ((int?)pointStyle.Element(C + "idx")?.Attribute("val") >= chart.Categories.Count) pointStyle.Remove();
            updated = part with { Bytes = Save(xml) };
            return true;

            bool ShrinkReference(XElement? source, IReadOnlyList<CellValue> values, bool numeric)
            {
                var reference = source?.Element(C + (numeric ? "numRef" : "strRef"));
                var formula = reference?.Element(C + "f");
                var cache = reference?.Element(C + (numeric ? "numCache" : "strCache"));
                var count = cache?.Element(C + "ptCount");
                if (formula is null || cache is null || count is null || !TryRange(formula.Value, out var cells)
                    || cells.Count <= values.Count || oldCount is { } n && n != cells.Count) return false;
                var points = cache.Elements(C + "pt").ToArray();
                if (points.Length != cells.Count) return false;
                for (var index = 0; index < points.Length; index++)
                {
                    if ((int?)points[index].Attribute("idx") != index || points[index].Element(C + "v") is not { } value) return false;
                    if (index >= values.Count) continue;
                    if (numeric ? !double.TryParse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var old) || old != values[index].Number
                        : value.Value != values[index].Text) return false;
                }
                var range = formula.Value[(formula.Value.LastIndexOf('!') + 1)..].Split(':');
                if (!TryCell(range[0], out _) || !TryCell(cells[values.Count - 1].Cell, out var end)) return false;
                oldCount = cells.Count;
                foreach (var point in points.Skip(values.Count)) point.Remove();
                count.SetAttributeValue("val", values.Count);
                var bang = formula.Value.LastIndexOf('!');
                formula.Value = formula.Value[..(bang + 1)] + range[0] + ":$" + ColumnName(end.Column)
                    + "$" + end.Row.ToString(CultureInfo.InvariantCulture);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or XmlException or ArgumentException or OverflowException) { return false; }
    }

    // Append only to empty worksheet cells. Never shift rows or resize tables in an imported workbook.
    private static bool TryUpdateImportedGrowth(Chart chart, PreservedPart part, IReadOnlyList<PreservedPart> parts,
        out PreservedPart updatedChart, out PreservedPart updatedWorkbook)
    {
        updatedChart = updatedWorkbook = null!;
        if (chart.Kind is ChartKind.Scatter or ChartKind.Bubble or ChartKind.Combo or ChartKind.Stock
            || chart.CategoryParentLevels.Count != 0 || chart.Categories.Count is < 2 or > 100_000
            || chart.Series.Count == 0 || chart.Series.Any(s => s.Values.Count != chart.Categories.Count
                || s.Values.Any(v => !double.IsFinite(v)))) return false;
        try
        {
            var xml = Load(part.Bytes);
            var relId = (string?)xml.Root?.Element(C + "externalData")?.Attribute(R + "id");
            var relPart = parts.FirstOrDefault(p => p.PartName == "/" + OpcPathHelper.GetRelationshipPartPath(part.PartName));
            if (relId is null || relPart is null) return false;
            var rel = Load(relPart.Bytes).Root?.Elements(OpcRelationships.Namespace + "Relationship")
                .FirstOrDefault(e => (string?)e.Attribute("Id") == relId);
            if ((string?)rel?.Attribute("TargetMode") == "External"
                || ((string?)rel?.Attribute("Type"))?.EndsWith("/package", StringComparison.Ordinal) != true
                || (string?)rel?.Attribute("Target") is not { } target) return false;
            var path = "/" + OpcPathHelper.ResolveRelationshipTargetZipPath(OpcPathHelper.GetDirectoryName(part.PartName), target);
            var workbook = parts.FirstOrDefault(p => p.PartName == path);
            if (workbook is null || parts.Where(p => p.PartName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) && p != relPart)
                .Any(p => ReferencesWorkbook(p, path))) return false;
            var series = xml.Root?.Element(C + "chart")?.Element(C + "plotArea")?.Elements()
                .SelectMany(p => p.Elements(C + "ser")).ToArray() ?? [];
            if (series.Length != chart.Series.Count) return false;
            var edits = new Dictionary<(string Sheet, string Cell), CellValue>();
            var mapped = new Dictionary<(string Sheet, string Cell), CellValue>();
            var formulas = new HashSet<XElement>();
            int? oldCount = null;
            for (var i = 0; i < series.Length; i++)
            {
                if (!GrowReference(series[i].Element(C + "cat"), chart.Categories.Select(s => new CellValue(null, s)).ToArray(), false)
                    || !GrowReference(series[i].Element(C + "val"), chart.Series[i].Values.Select(v => new CellValue(v, null)).ToArray(), true))
                    return false;
            }
            if (edits.Count == 0 || xml.Descendants(C + "f").Where(f => !formulas.Contains(f))
                .Any(f => !TryRange(f.Value, out var cells, allowRectangle: true) || cells.Any(edits.ContainsKey))
                || !TryUpdateWorkbook(workbook.Bytes, edits, out var bytes, allowNewRows: true)) return false;
            updatedChart = part with { Bytes = Save(xml) };
            updatedWorkbook = workbook with { Bytes = bytes };
            return true;

            bool GrowReference(XElement? source, IReadOnlyList<CellValue> values, bool numeric)
            {
                var reference = source?.Element(C + (numeric ? "numRef" : "strRef"));
                var formula = reference?.Element(C + "f");
                var cache = reference?.Element(C + (numeric ? "numCache" : "strCache"));
                var count = cache?.Element(C + "ptCount");
                if (formula is null || cache is null || count is null || !TryRange(formula.Value, out var cells)
                    || cells.Count == 0 || cells.Count >= values.Count || oldCount is { } n && n != cells.Count) return false;
                var range = formula.Value[(formula.Value.LastIndexOf('!') + 1)..].Split(':');
                if (!TryCell(range[0], out var first) || !TryCell(range[^1], out var last)
                    || first.Column != last.Column || first.Row + values.Count - 1 > 1048576) return false;
                oldCount = cells.Count;
                var points = cache.Elements(C + "pt").ToArray();
                if (points.Length != cells.Count) return false;
                for (var index = 0; index < points.Length; index++)
                {
                    if ((int?)points[index].Attribute("idx") != index || points[index].Element(C + "v") is not { } value) return false;
                    if (numeric ? !double.TryParse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var old) || old != values[index].Number
                        : value.Value != values[index].Text) return false;
                    if (mapped.TryGetValue(cells[index], out var existing) && existing != values[index]) return false;
                    mapped[cells[index]] = values[index];
                }
                var sheet = cells[0].Sheet;
                var extension = cache.Element(C + "extLst");
                for (var index = cells.Count; index < values.Count; index++)
                {
                    var key = (sheet, ColumnName(first.Column) + (first.Row + index).ToString(CultureInfo.InvariantCulture));
                    var desired = values[index] with { RequireMissing = true };
                    if (mapped.TryGetValue(key, out var existing) && existing != desired) return false;
                    mapped[key] = edits[key] = desired;
                    var value = numeric ? values[index].Number!.Value.ToString("R", CultureInfo.InvariantCulture) : values[index].Text ?? "";
                    var point = new XElement(C + "pt", new XAttribute("idx", index), new XElement(C + "v", value));
                    if (extension is null) cache.Add(point); else extension.AddBeforeSelf(point);
                }
                count.SetAttributeValue("val", values.Count);
                var bang = formula.Value.LastIndexOf('!');
                formula.Value = formula.Value[..(bang + 1)] + range[0] + ":$" + ColumnName(first.Column)
                    + "$" + (first.Row + values.Count - 1).ToString(CultureInfo.InvariantCulture);
                formulas.Add(formula);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or XmlException or ArgumentException or OverflowException
            or WorkbookTooLargeException or WorkbookInvalidException) { return false; }
    }
}
