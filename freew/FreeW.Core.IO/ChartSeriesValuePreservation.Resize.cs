using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Opc;
using FreeW.Core.Model;

namespace FreeW.Core.IO;

internal static partial class ChartSeriesValuePreservation
{
    // Resize only the exact simple workbook layout produced by our writer. Arbitrary
    // workbooks can contain formulas, tables or unrelated cells in the growth area.
    private static bool TryUpdateSimpleResize(Chart chart, PreservedPart part, IReadOnlyList<PreservedPart> parts,
        out PreservedPart updatedChart, out PreservedPart updatedWorkbook)
    {
        updatedChart = updatedWorkbook = null!;
        if (chart.Kind is ChartKind.Scatter or ChartKind.Bubble or ChartKind.Combo or ChartKind.Stock
            || chart.CategoryParentLevels.Count != 0 || chart.Categories.Count == 0
            || chart.Series.Count == 0 || chart.Series.Any(s => s.Values.Count != chart.Categories.Count
                || s.Values.Any(v => !double.IsFinite(v))))
            return false;
        try
        {
            var xml = Load(part.Bytes);
            var relId = (string?)xml.Root?.Element(C + "externalData")?.Attribute(R + "id");
            var relPart = parts.FirstOrDefault(p => p.PartName == "/" + OpcPathHelper.GetRelationshipPartPath(part.PartName));
            if (relId is null || relPart is null)
                return false;
            var rel = Load(relPart.Bytes).Root?.Elements(OpcRelationships.Namespace + "Relationship")
                .FirstOrDefault(e => (string?)e.Attribute("Id") == relId);
            if ((string?)rel?.Attribute("TargetMode") == "External"
                || ((string?)rel?.Attribute("Type"))?.EndsWith("/package", StringComparison.Ordinal) != true
                || (string?)rel?.Attribute("Target") is not { } target)
                return false;
            var path = "/" + OpcPathHelper.ResolveRelationshipTargetZipPath(OpcPathHelper.GetDirectoryName(part.PartName), target);
            var workbook = parts.FirstOrDefault(p => p.PartName == path);
            if (workbook is null || parts.Where(p => p.PartName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) && p != relPart)
                .Any(p => ReferencesWorkbook(p, path)))
                return false;
            var series = xml.Root?.Element(C + "chart")?.Element(C + "plotArea")?.Elements()
                .SelectMany(p => p.Elements(C + "ser")).ToArray() ?? [];
            if (series.Length != chart.Series.Count)
                return false;

            var original = chart.Clone();
            original.Source = null;
            original.Categories.Clear();
            var category = series[0].Element(C + "cat");
            var labels = ReadPoints(category?.Element(C + "strRef")?.Element(C + "strCache"));
            if (labels is null || labels.Count == 0 || labels.Count == chart.Categories.Count)
                return false;
            original.Categories.AddRange(labels);
            for (var i = 0; i < series.Length; i++)
            {
                var values = ReadPoints(series[i].Element(C + "val")?.Element(C + "numRef")?.Element(C + "numCache"));
                if (values is null || values.Count != labels.Count)
                    return false;
                original.Series[i].Values.Clear();
                foreach (var value in values)
                {
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
                        return false;
                    original.Series[i].Values.Add(number);
                }
            }

            // Check both the chart references and every workbook part before replacing
            // anything. This also rejects changed series names and nonstandard caches.
            for (var i = 0; i < series.Length; i++)
                if (!Same(series[i].Element(C + "cat"), DocxWriter.BuildCategoryCache(original))
                    || !Same(series[i].Element(C + "val"), DocxWriter.BuildValueCache(original, original.Series[i].Values, i)))
                    return false;
            if (!SamePackage(workbook.Bytes, DocxWriter.BuildChartWorkbook(original)))
                return false;
            for (var i = 0; i < series.Length; i++)
            {
                series[i].Element(C + "cat")!.ReplaceWith(DocxWriter.BuildCategoryCache(chart));
                series[i].Element(C + "val")!.ReplaceWith(DocxWriter.BuildValueCache(chart, chart.Series[i].Values, i));
            }
            updatedChart = part with { Bytes = Save(xml) };
            updatedWorkbook = workbook with { Bytes = DocxWriter.BuildChartWorkbook(chart) };
            return true;
        }
        catch (Exception ex) when (ex is IOException or XmlException or ArgumentException or InvalidDataException)
        {
            return false;
        }
    }

    private static List<string>? ReadPoints(XElement? cache)
    {
        if (cache is null)
            return null;
        var points = cache.Elements(C + "pt").ToArray();
        var values = new string?[points.Length];
        foreach (var point in points)
        {
            if (!int.TryParse((string?)point.Attribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                || index < 0 || index >= values.Length || values[index] is not null || point.Element(C + "v") is not { } value)
                return null;
            values[index] = value.Value;
        }
        return values.All(v => v is not null) ? values.Select(v => v!).ToList() : null;
    }

    private static bool Same(XElement? left, XElement right)
    {
        static XElement Normalize(XElement element)
        {
            var copy = new XElement(element);
            copy.DescendantNodes().OfType<XText>().Where(t => string.IsNullOrWhiteSpace(t.Value)
                && t.Parent?.HasElements == true).Remove();
            return copy;
        }
        return left is not null && XNode.DeepEquals(Normalize(left), Normalize(right));
    }

    private static bool SamePackage(byte[] left, byte[] right)
    {
        if (left.Length > 32 * 1024 * 1024)
            return false;
        using var a = new ZipArchive(new MemoryStream(left), ZipArchiveMode.Read);
        using var b = new ZipArchive(new MemoryStream(right), ZipArchiveMode.Read);
        WorkbookOpenSizeGuard.EnsureArchiveWithinLimits(a, 128 * 1024 * 1024);
        if (a.Entries.Count != b.Entries.Count)
            return false;
        foreach (var entry in b.Entries)
        {
            var other = a.GetEntry(entry.FullName);
            if (other is null || other.Length != entry.Length)
                return false;
            using var x = other.Open();
            using var y = entry.Open();
            using var xb = new MemoryStream();
            using var yb = new MemoryStream();
            x.CopyTo(xb);
            y.CopyTo(yb);
            if (!xb.ToArray().AsSpan().SequenceEqual(yb.ToArray()))
                return false;
        }
        return true;
    }
}
