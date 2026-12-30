using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Opc;
using FreeW.Core.Model;

namespace FreeW.Core.IO;

internal static partial class ChartSeriesValuePreservation
{
    private static Dictionary<string, PreservedPart> PrepareSharedWorkbooks(
        IReadOnlyList<Chart> charts, IReadOnlyList<PreservedPart> parts)
    {
        var result = new Dictionary<string, PreservedPart>(StringComparer.Ordinal);
        var byName = parts.ToDictionary(p => p.PartName, StringComparer.Ordinal);
        var sources = charts.Select(chart => (Chart: chart, Name: chart.Source!.Drawing.References[0].PreservedPartName))
            .Where(item => byName.ContainsKey(item.Name))
            .Select(item => (item.Chart, Part: byName[item.Name], Workbook: FindWorkbook(byName[item.Name], byName)))
            .Where(item => item.Workbook is not null)
            .GroupBy(item => item.Workbook!.PartName, StringComparer.Ordinal);

        foreach (var group in sources)
        {
            try
            {
                if (group.GroupBy(item => item.Part.PartName, StringComparer.Ordinal).Any(g => g.Count() != 1))
                    continue;
                var workbook = group.First().Workbook!;
                var owners = parts.Where(p => p.PartName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)
                    && ReferencesWorkbook(p, workbook.PartName)).ToArray();
                if (owners.Length < 2)
                    continue;
                var needsUpdate = group.Any(item =>
                    item.Chart.Source!.SizeIndependentFingerprint != ChartSourceFingerprint.ComputeWithoutSize(item.Chart)
                    && item.Chart.Source.SeriesValuesIndependentFingerprint == ChartSourceFingerprint.ComputeWithoutSeriesValues(item.Chart)
                    && !TryShrinkImportedRanges(item.Chart, item.Part, out _));
                if (!needsUpdate)
                    continue;

                // Every package relationship must belong to a chart that actually uses it as externalData.
                var chartParts = new List<PreservedPart>();
                foreach (var owner in owners)
                {
                    var marker = owner.PartName.LastIndexOf("/_rels/", StringComparison.Ordinal);
                    if (marker < 0 || !owner.PartName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
                        break;
                    var name = owner.PartName[..marker] + "/" + owner.PartName[(marker + 7)..^5];
                    if (!byName.TryGetValue(name, out var part) || FindWorkbook(part, byName)?.PartName != workbook.PartName)
                        break;
                    chartParts.Add(part);
                }
                if (chartParts.Count != owners.Length || chartParts.Select(p => p.PartName).Distinct().Count() != owners.Length)
                    throw new InvalidOperationException("The shared workbook has an unsupported owner; its chart data cannot be updated safely.");

                var edits = new Dictionary<(string Sheet, string Cell), CellValue>();
                var shortened = new Dictionary<string, PreservedPart>(StringComparer.Ordinal);
                var valid = true;
                foreach (var item in group)
                {
                    var source = item.Chart.Source!;
                    if (source.SizeIndependentFingerprint == ChartSourceFingerprint.ComputeWithoutSize(item.Chart))
                        continue;
                    if (TryShrinkImportedRanges(item.Chart, item.Part, out var smaller))
                    {
                        shortened.Add(smaller.PartName, smaller);
                        continue;
                    }
                    if (source.SeriesValuesIndependentFingerprint != ChartSourceFingerprint.ComputeWithoutSeriesValues(item.Chart))
                    {
                        valid = false;
                        break;
                    }
                    var planned = new Dictionary<(string Sheet, string Cell), CellValue>();
                    if (!TryUpdate(item.Chart, item.Part, parts, out _, out _, planned))
                    {
                        valid = false;
                        break;
                    }
                    foreach (var edit in planned)
                    {
                        if (edits.TryGetValue(edit.Key, out var previous) && previous != edit.Value)
                        {
                            throw new InvalidOperationException("Charts sharing a workbook contain conflicting edits to the same cell.");
                        }
                        edits[edit.Key] = edit.Value;
                    }
                }
                if (!valid || edits.Count == 0 || !TryUpdateWorkbook(workbook.Bytes, edits, out var bytes))
                    throw new InvalidOperationException("The shared workbook edits cannot be applied safely.");

                var staged = new Dictionary<string, PreservedPart>(StringComparer.Ordinal);
                foreach (var part in chartParts)
                {
                    var current = shortened.GetValueOrDefault(part.PartName, part);
                    if (!TrySynchronizeNumericCaches(current, edits, out var updated))
                    {
                        valid = false;
                        break;
                    }
                    if (updated is not null || !ReferenceEquals(current, part))
                        staged.Add(part.PartName, updated ?? current);
                }
                if (!valid)
                    throw new InvalidOperationException("A chart cache referencing the shared workbook cannot be updated safely.");
                staged.Add(workbook.PartName, workbook with { Bytes = bytes });
                foreach (var replacement in staged)
                    result.Add(replacement.Key, replacement.Value);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or XmlException or ArgumentException
                or OverflowException or WorkbookTooLargeException or WorkbookInvalidException)
            {
                throw new InvalidOperationException("The shared chart workbook cannot be updated safely.", ex);
            }
        }
        return result;
    }

    private static PreservedPart? FindWorkbook(PreservedPart chart, IReadOnlyDictionary<string, PreservedPart> parts)
    {
        try
        {
            var root = Load(chart.Bytes).Root;
            var id = (string?)root?.Element(C + "externalData")?.Attribute(R + "id");
            var relPath = "/" + OpcPathHelper.GetRelationshipPartPath(chart.PartName);
            if (root?.Name != C + "chartSpace" || id is null || !parts.TryGetValue(relPath, out var relPart))
                return null;
            var rel = Load(relPart.Bytes).Root?.Elements(OpcRelationships.Namespace + "Relationship")
                .SingleOrDefault(e => (string?)e.Attribute("Id") == id);
            if ((string?)rel?.Attribute("TargetMode") == "External"
                || ((string?)rel?.Attribute("Type"))?.EndsWith("/package", StringComparison.Ordinal) != true
                || (string?)rel?.Attribute("Target") is not { } target)
                return null;
            var path = "/" + OpcPathHelper.ResolveRelationshipTargetZipPath(OpcPathHelper.GetDirectoryName(chart.PartName), target);
            return parts.GetValueOrDefault(path);
        }
        catch (Exception ex) when (ex is IOException or XmlException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool TrySynchronizeNumericCaches(PreservedPart part,
        Dictionary<(string Sheet, string Cell), CellValue> edits, out PreservedPart? updated)
    {
        updated = null;
        var xml = Load(part.Bytes);
        var changed = false;
        foreach (var formula in xml.Descendants(C + "f"))
        {
            // An unrecognized formula might refer to an edited cell. Do not publish stale caches.
            if (!TryRange(formula.Value, out var cells, allowRectangle: true))
                return false;
            if (!cells.Any(edits.ContainsKey))
                continue;
            var reference = formula.Parent;
            var cache = reference?.Element(C + "numCache");
            if (reference?.Name != C + "numRef" || cache is null)
                return false;
            var points = new Dictionary<int, XElement>();
            foreach (var point in cache.Elements(C + "pt"))
            {
                if (!int.TryParse((string?)point.Attribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                    || index < 0 || index >= cells.Count || point.Element(C + "v") is null || !points.TryAdd(index, point))
                    return false;
            }
            for (var index = 0; index < cells.Count; index++)
            {
                if (!edits.TryGetValue(cells[index], out var edit))
                    continue;
                if (edit.Number is not { } number || !points.TryGetValue(index, out var point))
                    return false;
                point.Element(C + "v")!.Value = number.ToString("R", CultureInfo.InvariantCulture);
                changed = true;
            }
        }
        if (changed)
            updated = part with { Bytes = Save(xml) };
        return true;
    }
}
