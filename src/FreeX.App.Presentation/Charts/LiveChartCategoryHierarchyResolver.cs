using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Refreshes imported multi-level category caches for rendering from their worksheet references.</summary>
internal static class LiveChartCategoryHierarchyResolver
{
    internal static ChartLayoutRequest Apply(Workbook workbook, ChartLayoutRequest request, SheetId? hostSheetId)
    {
        var chart = request.Chart;
        if (chart.MultiLevelCategoryXml.Count == 0)
            return request;

        var entries = new List<ChartSeriesRawXmlEntry>(chart.MultiLevelCategoryXml.Count);
        var changed = false;
        var caches = new Dictionary<string, XElement>(StringComparer.Ordinal);
        XNamespace ns = ChartCategoryHierarchy.ChartNamespace;
        foreach (var entry in chart.MultiLevelCategoryXml)
        {
            try
            {
                var root = ChartCategoryHierarchy.ReadRoot(entry.RawXml);
                var reference = root?.DescendantsAndSelf(ns + "multiLvlStrRef").FirstOrDefault();
                var formula = reference?.Element(ns + "f")?.Value.Trim().TrimStart('=');
                if (reference is null || string.IsNullOrWhiteSpace(formula) ||
                    !ChartWorkbookReferenceResolver.TryParseReferenceRange(formula, hostSheetId ?? chart.DataRange.Start.Sheet,
                        name => workbook.GetSheet(name)?.Id, workbook.NamedRanges,
                        (name, sheet) => workbook.TryGetNamedRange(name, sheet, out var named) ? named : null, out var range) ||
                    workbook.GetSheet(range.Start.Sheet) is null)
                {
                    entries.Add(entry);
                    continue;
                }

                var vertical = !chart.SeriesInRows;
                var count = vertical ? range.RowCount : range.ColCount;
                var depth = vertical ? range.ColCount : range.RowCount;
                // Bound cache construction for unusually large or malformed references.
                if (depth < 2 || (ulong)count * depth > 1_000_000)
                {
                    entries.Add(entry);
                    continue;
                }

                if (!caches.TryGetValue(formula, out var cache))
                {
                    var read = ViewportService.CreateChartDataCellReader(workbook,
                        new ChartModel { DataRange = range }, includeHiddenCells: true);
                    cache = new XElement(ns + "multiLvlStrCache",
                        new XElement(ns + "ptCount", new XAttribute("val", count)));
                    for (uint level = 0; level < depth; level++)
                    {
                        var points = new XElement(ns + "lvl");
                        string? previous = null;
                        for (uint index = 0; index < count; index++)
                        {
                            var row = range.Start.Row + (vertical ? index : depth - 1 - level);
                            var col = range.Start.Col + (vertical ? depth - 1 - level : index);
                            var (_, text) = read(row, col);
                            if (level == 0 || (!string.IsNullOrEmpty(text) && text != previous))
                                points.Add(new XElement(ns + "pt", new XAttribute("idx", index), new XElement(ns + "v", text)));
                            if (!string.IsNullOrEmpty(text))
                                previous = text;
                        }
                        cache.Add(points);
                    }
                    caches.Add(formula, cache);
                }
                reference.Element(ns + "multiLvlStrCache")?.Remove();
                reference.Add(new XElement(cache));
                var raw = root!.ToString(SaveOptions.DisableFormatting);
                if (raw.Length > 4_000_000)
                {
                    entries.Add(entry);
                    continue;
                }
                entries.Add(entry with { RawXml = raw });
                changed = true;
            }
            catch (XmlException)
            {
                entries.Add(entry);
            }
        }
        if (!changed)
            return request;
        var projection = chart.ShallowClone();
        projection.MultiLevelCategoryXml = entries;
        return request.WithChart(projection);
    }
}
