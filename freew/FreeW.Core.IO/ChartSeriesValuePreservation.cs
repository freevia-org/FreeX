using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Opc;
using FreeW.Core.Model;

namespace FreeW.Core.IO;

/// <summary>Updates simple chart data references without replacing the embedded workbook.</summary>
internal static partial class ChartSeriesValuePreservation
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static IReadOnlyList<PreservedPart> Prepare(IEnumerable<Chart> charts, IReadOnlyList<PreservedPart> parts)
    {
        var candidates = charts.Where(chart => chart.Source?.Drawing.References.Count == 1).ToArray();
        var replacements = PrepareSharedWorkbooks(candidates, parts);
        var groups = candidates
            .GroupBy(chart => chart.Source!.Drawing.References[0].PreservedPartName, StringComparer.Ordinal);
        foreach (var group in groups)
        {
            if (replacements.ContainsKey(group.Key))
                continue;
            // A shared chart cannot be rewritten independently for two drawing instances.
            if (group.Count() != 1)
                continue;
            var chart = group.Single();
            var chartPart = parts.FirstOrDefault(part => part.PartName == group.Key);
            if (chartPart is not null && chart.Source!.DataIndependentFingerprint == ChartSourceFingerprint.ComputeWithoutData(chart)
                && TryShrinkImportedRanges(chart, chartPart, out var shortenedChart))
            {
                replacements[chartPart.PartName] = shortenedChart;
                continue;
            }
            if (chartPart is not null && chart.Source!.DataIndependentFingerprint == ChartSourceFingerprint.ComputeWithoutData(chart)
                && TryUpdateSimpleResize(chart, chartPart, parts, out var resizedChart, out var resizedWorkbook)
                && !replacements.ContainsKey(resizedWorkbook.PartName))
            {
                replacements[chartPart.PartName] = resizedChart;
                replacements[resizedWorkbook.PartName] = resizedWorkbook;
                continue;
            }
            if (chartPart is not null && chart.Source!.DataIndependentFingerprint == ChartSourceFingerprint.ComputeWithoutData(chart)
                && TryUpdateImportedGrowth(chart, chartPart, parts, out var grownChart, out var grownWorkbook)
                && !replacements.ContainsKey(grownWorkbook.PartName))
            {
                replacements[chartPart.PartName] = grownChart;
                replacements[grownWorkbook.PartName] = grownWorkbook;
                continue;
            }
            if (chartPart is not null && chart.Source!.DataIndependentFingerprint != ChartSourceFingerprint.ComputeWithoutData(chart)
                && chart.Source.DataAndTitleIndependentFingerprint == ChartSourceFingerprint.ComputeWithoutDataAndTitle(chart)
                && TryUpdateTitle(chart, chartPart, out var titledLiteral)
                && TryUpdateLiteralValues(chart, titledLiteral, out var titledLiteralData, updateLabels: true))
            {
                replacements[chartPart.PartName] = titledLiteralData;
                continue;
            }
            if (chartPart is not null && chart.Source!.Fingerprint != ChartSourceFingerprint.Compute(chart)
                && chart.Source.DataIndependentFingerprint == ChartSourceFingerprint.ComputeWithoutData(chart)
                && TryUpdateLiteralValues(chart, chartPart, out var literalData, updateLabels: true))
            {
                replacements[chartPart.PartName] = literalData;
                continue;
            }
            if (chartPart is not null
                && chart.Source!.Fingerprint != ChartSourceFingerprint.Compute(chart)
                && chart.Source!.SeriesValuesIndependentFingerprint == ChartSourceFingerprint.ComputeWithoutSeriesValues(chart)
                && TryUpdateLiteralValues(chart, chartPart, out var literalChart))
            {
                replacements[chartPart.PartName] = literalChart;
                continue;
            }
            if (chartPart is not null
                && chart.Source!.SizeIndependentFingerprint != ChartSourceFingerprint.ComputeWithoutSize(chart)
                && chart.Source.TitleIndependentFingerprint == ChartSourceFingerprint.ComputeWithoutSizeAndTitle(chart)
                && TryUpdateTitle(chart, chartPart, out var titledChart))
            {
                replacements[chartPart.PartName] = titledChart;
                continue;
            }
            if (chartPart is not null
                && chart.Source!.DataIndependentFingerprint != ChartSourceFingerprint.ComputeWithoutData(chart)
                && chart.Source.DataAndTitleIndependentFingerprint == ChartSourceFingerprint.ComputeWithoutDataAndTitle(chart)
                && TryUpdateTitle(chart, chartPart, out var titledDataChart)
                && TryUpdate(chart, titledDataChart, parts, out var updatedDataChart, out var dataWorkbook)
                && !replacements.ContainsKey(dataWorkbook.PartName))
            {
                replacements[chartPart.PartName] = updatedDataChart;
                replacements[dataWorkbook.PartName] = dataWorkbook;
                continue;
            }
            if (chart.Source!.SizeIndependentFingerprint == ChartSourceFingerprint.ComputeWithoutSize(chart)
                || chart.Source.DataIndependentFingerprint != ChartSourceFingerprint.ComputeWithoutData(chart)
                || ChartSourceFingerprint.OriginalDrawing(chart) is null)
                continue;
            if (chartPart is null || !TryUpdate(chart, chartPart, parts, out var updatedChart, out var updatedWorkbook))
                continue;
            if (replacements.ContainsKey(updatedWorkbook.PartName))
                continue;
            replacements[chartPart.PartName] = updatedChart;
            replacements[updatedWorkbook.PartName] = updatedWorkbook;
        }
        return replacements.Count == 0 ? parts : parts.Select(part =>
            replacements.GetValueOrDefault(part.PartName, part)).ToArray();
    }

    private static bool TryUpdateLiteralValues(Chart chart, PreservedPart part, out PreservedPart updated, bool updateLabels = false)
    {
        updated = null!;
        try
        {
            var xml = Load(part.Bytes);
            if (xml.Root?.Element(C + "externalData") is not null)
                return false;
            var series = xml.Root?.Element(C + "chart")?.Element(C + "plotArea")?.Elements()
                .SelectMany(plot => plot.Elements(C + "ser")).ToList() ?? [];
            if (chart.Kind == ChartKind.Combo)
                series = series.OrderBy(s => (int?)s.Element(C + "order")?.Attribute("val") ?? int.MaxValue).ToList();
            if (series.Count != chart.Series.Count || series.Count == 0)
                return false;

            for (var i = 0; i < series.Count; i++)
            {
                if (updateLabels)
                {
                    if (!UpdateLiteralSeriesName(series[i].Element(C + "tx"), chart.Series[i].Name))
                        return false;
                    if (chart.Kind is ChartKind.Scatter or ChartKind.Bubble)
                    {
                        var x = new List<double>();
                        foreach (var category in chart.Categories)
                        {
                            if (!double.TryParse(category, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                                || !double.IsFinite(number))
                                return false;
                            x.Add(number);
                        }
                        if (!UpdateLiteralNumbers(series[i].Element(C + "xVal"), x, allowUnchangedReference: true)
                            || chart.Kind == ChartKind.Bubble && !UpdateLiteralNumbers(series[i].Element(C + "bubbleSize"),
                                chart.Series[i].BubbleSizes, allowUnchangedReference: true))
                            return false;
                    }
                    else if (!UpdateLiteralLabels(series[i].Element(C + "cat"), chart.Categories))
                        return false;
                }
                var source = series[i].Element(C + (chart.Kind is ChartKind.Scatter or ChartKind.Bubble ? "yVal" : "val"));
                if (!UpdateLiteralNumbers(source, chart.Series[i].Values, allowUnchangedReference: false))
                    return false;
            }
            updated = part with { Bytes = Save(xml) };
            return true;
        }
        catch (Exception ex) when (ex is IOException or XmlException or ArgumentException or OverflowException)
        {
            return false;
        }
    }

    private static bool UpdateLiteralNumbers(XElement? source, IReadOnlyList<double> values, bool allowUnchangedReference)
    {
        var literal = source?.Element(C + "numLit");
        var cache = literal ?? (allowUnchangedReference ? source?.Element(C + "numRef")?.Element(C + "numCache") : null);
        var points = cache?.Elements(C + "pt").ToArray() ?? [];
        if (cache is null || points.Length != values.Count)
            return false;
        var seen = new HashSet<int>();
        foreach (var point in points)
        {
            if (!int.TryParse((string?)point.Attribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                || index < 0 || index >= values.Count || !seen.Add(index) || !double.IsFinite(values[index])
                || point.Element(C + "v") is not { } value)
                return false;
            if (double.TryParse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var old) && old == values[index])
                continue;
            if (literal is null)
                return false;
            value.Value = values[index].ToString("R", CultureInfo.InvariantCulture);
        }
        return true;
    }

    private static bool UpdateLiteralLabels(XElement? source, IReadOnlyList<string> labels)
    {
        var literal = source?.Element(C + "strLit");
        var cache = literal ?? source?.Element(C + "strRef")?.Element(C + "strCache");
        var points = cache?.Elements(C + "pt").ToArray() ?? [];
        if (cache is null || points.Length != labels.Count)
            return false;
        var seen = new HashSet<int>();
        foreach (var point in points)
        {
            if (!int.TryParse((string?)point.Attribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                || index < 0 || index >= labels.Count || !seen.Add(index) || point.Element(C + "v") is not { } value)
                return false;
            if (value.Value != labels[index])
            {
                if (literal is null)
                    return false;
                value.Value = labels[index];
            }
        }
        return true;
    }

    private static bool UpdateLiteralSeriesName(XElement? source, string? name)
    {
        if (source is null)
            return name is null;
        if (source.Element(C + "v") is { } value)
        {
            if (name is null)
                return false;
            value.Value = name;
            return true;
        }
        var cached = source.Element(C + "strRef")?.Element(C + "strCache")?.Elements(C + "pt").ToArray();
        return cached is { Length: 1 } && cached[0].Element(C + "v")?.Value == name;
    }

    public static bool WasUpdated(Chart chart, IReadOnlyList<PreservedPart> parts, IReadOnlyList<PreservedPart> original)
    {
        if (chart.Source?.Drawing.References.Count != 1)
            return false;
        var name = chart.Source.Drawing.References[0].PreservedPartName;
        var part = parts.FirstOrDefault(p => p.PartName == name);
        return part is not null && !ReferenceEquals(part, original.FirstOrDefault(p => p.PartName == name));
    }

    private static bool TryUpdateTitle(Chart chart, PreservedPart part, out PreservedPart updated)
    {
        updated = null!;
        try
        {
            var xml = Load(part.Bytes);
            var chartElement = xml.Root?.Element(C + "chart");
            if (chartElement is null)
                return false;
            if (ReadTitle(chartElement) != NullIfEmpty(chart.Title))
            {
                UpdateTitleElement(chartElement, chart.Title, chartLevel: true);
                if (chartElement.Element(C + "autoTitleDeleted") is { } deleted)
                    deleted.SetAttributeValue("val", string.IsNullOrEmpty(chart.Title) ? "1" : "0");
                else if (string.IsNullOrEmpty(chart.Title))
                    chartElement.AddFirst(new XElement(C + "autoTitleDeleted", new XAttribute("val", "1")));
            }
            var plot = chartElement.Element(C + "plotArea");
            var showLegend = ChartQuickLayout.FindById(chart.QuickLayoutId)?.ShowLegend ?? chart.ShowLegend;
            var legend = chartElement.Element(C + "legend");
            if (!showLegend)
                legend?.Remove();
            else if (legend is null)
            {
                if (plot is null)
                    return false;
                plot.AddAfterSelf(new XElement(C + "legend",
                    new XElement(C + "legendPos", new XAttribute("val", "b")),
                    new XElement(C + "overlay", new XAttribute("val", "0"))));
            }
            foreach (var (position, value) in new[] { ("b", chart.CategoryAxisTitle), ("l", chart.ValueAxisTitle) })
            {
                var axes = plot?.Elements().Where(e => (e.Name == C + "catAx" || e.Name == C + "valAx")
                    && (string?)e.Element(C + "axPos")?.Attribute("val") == position).ToArray() ?? [];
                var old = axes.Select(ReadTitle).LastOrDefault(title => title is not null);
                if (old == NullIfEmpty(value))
                    continue;
                // Secondary axes cannot be distinguished by the model's single title per direction.
                if (axes.Length != 1)
                    return false;
                UpdateTitleElement(axes[0], value, chartLevel: false);
            }
            updated = part with { Bytes = Save(xml) };
            return true;
        }
        catch (Exception ex) when (ex is IOException or XmlException or ArgumentException)
        {
            return false;
        }
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private static string? ReadTitle(XElement parent) => NullIfEmpty(string.Concat(
        parent.Element(C + "title")?.Descendants(A + "t").Select(t => t.Value) ?? []));

    private static void UpdateTitleElement(XElement parent, string? value, bool chartLevel)
    {
        var title = parent.Element(C + "title");
        if (string.IsNullOrEmpty(value))
        {
            title?.Remove();
            return;
        }
        if (title is null)
        {
            var replacement = DocxWriter.BuildChartTitle(value);
            if (chartLevel)
                parent.AddFirst(replacement);
            else if ((parent.Element(C + "numFmt") ?? parent.Element(C + "majorTickMark")
                ?? parent.Element(C + "minorTickMark") ?? parent.Element(C + "tickLblPos")
                ?? parent.Element(C + "spPr") ?? parent.Element(C + "txPr") ?? parent.Element(C + "crossAx")) is { } next)
                next.AddBeforeSelf(replacement);
            else
                parent.Add(replacement);
            return;
        }
        var tx = title.Element(C + "tx");
        var texts = tx?.Element(C + "rich")?.Descendants(A + "t").ToArray() ?? [];
        if (texts.Length > 0)
        {
            texts[0].Value = value;
            foreach (var text in texts.Skip(1))
                text.Value = string.Empty;
        }
        else
        {
            var replacement = DocxWriter.BuildChartTitle(value).Element(C + "tx")!;
            if (tx is null) title.AddFirst(replacement);
            else tx.ReplaceWith(replacement);
        }
    }

    private static bool TryUpdate(Chart chart, PreservedPart chartPart, IReadOnlyList<PreservedPart> parts,
        out PreservedPart updatedChart, out PreservedPart updatedWorkbook,
        Dictionary<(string Sheet, string Cell), CellValue>? sharedEdits = null)
    {
        updatedChart = updatedWorkbook = null!;
        try
        {
            var xml = Load(chartPart.Bytes);
            var space = xml.Root;
            var relId = (string?)space?.Element(C + "externalData")?.Attribute(R + "id");
            var relPath = "/" + OpcPathHelper.GetRelationshipPartPath(chartPart.PartName);
            var relPart = parts.FirstOrDefault(part => part.PartName == relPath);
            if (relId is null || relPart is null)
                return false;
            var rel = Load(relPart.Bytes).Root?.Elements(OpcRelationships.Namespace + "Relationship")
                .FirstOrDefault(e => (string?)e.Attribute("Id") == relId);
            if ((string?)rel?.Attribute("TargetMode") == "External"
                || ((string?)rel?.Attribute("Type"))?.EndsWith("/package", StringComparison.Ordinal) != true
                || (string?)rel?.Attribute("Target") is not { } target)
                return false;
            var workbookPath = "/" + OpcPathHelper.ResolveRelationshipTargetZipPath(
                OpcPathHelper.GetDirectoryName(chartPart.PartName), target);
            var workbook = parts.FirstOrDefault(part => part.PartName == workbookPath);
            if (workbook is null)
                return false;
            // Do not change a workbook shared by another chart part.
            if (sharedEdits is null && parts.Where(p => p.PartName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) && p != relPart)
                .Any(p => ReferencesWorkbook(p, workbookPath)))
                return false;

            var series = space?.Element(C + "chart")?.Element(C + "plotArea")?.Elements()
                .SelectMany(plot => plot.Elements(C + "ser")).ToList() ?? [];
            if (chart.Kind == ChartKind.Combo)
                series = series.OrderBy(s => (int?)s.Element(C + "order")?.Attribute("val") ?? int.MaxValue).ToList();
            if (series.Count != chart.Series.Count)
                return false;

            var mapped = new Dictionary<(string Sheet, string Cell), CellValue>();
            var edits = new Dictionary<(string Sheet, string Cell), CellValue>();
            var valueFormulas = new HashSet<XElement>();
            var updateLabels = chart.Source!.SeriesValuesIndependentFingerprint != ChartSourceFingerprint.ComputeWithoutSeriesValues(chart);
            for (var i = 0; i < series.Count; i++)
            {
                if (!UpdateNumbers(series[i].Element(C + (chart.Kind is ChartKind.Scatter or ChartKind.Bubble ? "yVal" : "val")),
                    chart.Series[i].Values, mapped, edits, valueFormulas))
                    return false;
            }
            if (updateLabels)
            {
                var numericX = chart.Kind is ChartKind.Scatter or ChartKind.Bubble;
                var numericCategories = !numericX && series.Any(s => s.Element(C + "cat")?.Element(C + "numRef") is not null);
                var xValues = new List<double>();
                if (numericX || numericCategories)
                {
                    foreach (var category in chart.Categories)
                    {
                        if (!double.TryParse(category, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) || !double.IsFinite(x))
                            return false;
                        xValues.Add(x);
                    }
                }
                for (var i = 0; i < series.Count; i++)
                {
                    var categories = series[i].Element(C + (numericX ? "xVal" : "cat"));
                    var categoriesUpdated = chart.CategoryParentLevels.Count > 0
                        ? UpdateMultiLevelStrings(categories, chart, mapped, edits, valueFormulas)
                        : numericX || categories?.Element(C + "numRef") is not null
                            ? UpdateNumbers(categories, xValues, mapped, edits, valueFormulas)
                            : UpdateStrings(categories, chart.Categories, mapped, edits, valueFormulas);
                    if (!categoriesUpdated)
                        return false;
                    if (chart.Kind == ChartKind.Bubble
                        && !UpdateNumbers(series[i].Element(C + "bubbleSize"), chart.Series[i].BubbleSizes, mapped, edits, valueFormulas))
                        return false;
                    var title = series[i].Element(C + "tx");
                    if (chart.Series[i].Name is not { } name)
                    {
                        if (title is not null)
                            return false;
                    }
                    else if (!UpdateStrings(title, [name], mapped, edits, valueFormulas))
                        return false;
                }
            }
            // A cell used by a category, label, or other chart reference needs its own cache update.
            if (xml.Descendants(C + "f").Where(f => !valueFormulas.Contains(f))
                .Any(f => TryRange(f.Value, out var cells, allowRectangle: true) && cells.Any(edits.ContainsKey)))
                return false;
            if (edits.Count == 0 || !TryUpdateWorkbook(workbook.Bytes, edits, out var bytes))
                return false;
            if (sharedEdits is not null)
                foreach (var edit in edits)
                    sharedEdits.Add(edit.Key, edit.Value);
            updatedChart = chartPart with { Bytes = Save(xml) };
            updatedWorkbook = workbook with { Bytes = bytes };
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or XmlException or ArgumentException
            or OverflowException or WorkbookTooLargeException or WorkbookInvalidException)
        {
            return false;
        }
    }

    private static bool UpdateNumbers(XElement? source, IReadOnlyList<double> values,
        Dictionary<(string Sheet, string Cell), CellValue> mapped, Dictionary<(string Sheet, string Cell), CellValue> edits,
        HashSet<XElement> formulas)
    {
        var reference = source?.Element(C + "numRef");
        var formula = reference?.Element(C + "f");
        var points = reference?.Element(C + "numCache")?.Elements(C + "pt").ToArray() ?? [];
        if (formula is null || points.Length != values.Count || !TryRange(formula.Value, out var cells)
            || cells.Count != values.Count)
            return false;
        formulas.Add(formula);
        var seen = new HashSet<int>();
        foreach (var point in points)
        {
            if (!int.TryParse((string?)point.Attribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                || index < 0 || index >= values.Count || !seen.Add(index) || !double.IsFinite(values[index])
                || point.Element(C + "v") is not { } value)
                return false;
            var key = cells[index];
            var desired = new CellValue(values[index], null);
            if (mapped.TryGetValue(key, out var existing) && existing != desired)
                return false;
            mapped[key] = desired;
            if (double.TryParse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var old) && old == values[index])
                continue;
            edits[key] = desired;
            value.Value = values[index].ToString("R", CultureInfo.InvariantCulture);
        }
        return true;
    }

    private static bool UpdateStrings(XElement? source, IReadOnlyList<string> values,
        Dictionary<(string Sheet, string Cell), CellValue> mapped, Dictionary<(string Sheet, string Cell), CellValue> edits,
        HashSet<XElement> formulas)
    {
        var reference = source?.Element(C + "strRef");
        var formula = reference?.Element(C + "f");
        var points = reference?.Element(C + "strCache")?.Elements(C + "pt").ToArray() ?? [];
        if (formula is null || points.Length != values.Count || !TryRange(formula.Value, out var cells)
            || cells.Count != values.Count)
            return false;
        formulas.Add(formula);
        var seen = new HashSet<int>();
        foreach (var point in points)
        {
            if (!int.TryParse((string?)point.Attribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                || index < 0 || index >= values.Count || !seen.Add(index) || point.Element(C + "v") is not { } value)
                return false;
            var key = cells[index];
            var desired = new CellValue(null, values[index]);
            if (mapped.TryGetValue(key, out var existing) && existing != desired)
                return false;
            mapped[key] = desired;
            if (value.Value != values[index])
            {
                edits[key] = desired;
                value.Value = values[index];
            }
        }
        return true;
    }

    private static bool UpdateMultiLevelStrings(XElement? source, Chart chart,
        Dictionary<(string Sheet, string Cell), CellValue> mapped, Dictionary<(string Sheet, string Cell), CellValue> edits,
        HashSet<XElement> formulas)
    {
        var reference = source?.Element(C + "multiLvlStrRef");
        var formula = reference?.Element(C + "f");
        var levels = reference?.Element(C + "multiLvlStrCache")?.Elements(C + "lvl").ToArray() ?? [];
        var width = chart.CategoryParentLevels.Count + 1;
        if (formula is null || levels.Length != width || !TryRange(formula.Value, out var cells, allowRectangle: true))
            return false;

        var range = formula.Value[(formula.Value.LastIndexOf('!') + 1)..].Split(':');
        if (!TryCell(range[0], out var first) || !TryCell(range[^1], out var last)
            || last.Column - first.Column + 1 != width || last.Row - first.Row + 1 != chart.Categories.Count)
            return false;
        formulas.Add(formula);
        for (var level = 0; level < width; level++)
        {
            IReadOnlyList<string?> values = level == 0
                ? (IReadOnlyList<string?>)chart.Categories
                : chart.CategoryParentLevels[level - 1];
            if (values.Count != chart.Categories.Count)
                return false;
            var points = new Dictionary<int, XElement>();
            foreach (var point in levels[level].Elements(C + "pt"))
            {
                if (!int.TryParse((string?)point.Attribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                    || index < 0 || index >= values.Count || !points.TryAdd(index, point)
                    || point.Element(C + "v") is null)
                    return false;
            }
            var next = levels[level].Element(C + "extLst");
            for (var index = values.Count - 1; index >= 0; index--)
            {
                var text = values[index];
                points.TryGetValue(index, out var point);
                if (point is null && text is null)
                    continue;
                // Cache levels run from the leaf outward; worksheet columns run in reverse.
                var key = cells[index * width + width - 1 - level];
                var desired = new CellValue(null, text, RequireMissing: point is null);
                if (mapped.TryGetValue(key, out var existing) && existing != desired)
                    return false;
                mapped[key] = desired;
                if (point?.Element(C + "v")?.Value == text)
                {
                    if (point is not null) next = point;
                    continue;
                }
                edits[key] = desired;
                if (text is null)
                    point!.Remove();
                else if (point is not null)
                {
                    point.Element(C + "v")!.Value = text;
                    next = point;
                }
                else
                {
                    var added = new XElement(C + "pt", new XAttribute("idx", index), new XElement(C + "v", text));
                    if (next is null) levels[level].Add(added);
                    else next.AddBeforeSelf(added);
                    next = added;
                }
            }
        }
        return true;
    }

    private readonly record struct CellValue(double? Number, string? Text, bool RequireMissing = false);

    private static bool ReferencesWorkbook(PreservedPart part, string workbookPath)
    {
        try
        {
            var marker = part.PartName.LastIndexOf("/_rels/", StringComparison.Ordinal);
            if (marker < 0)
                return false;
            var ownerDirectory = part.PartName[..marker];
            return Load(part.Bytes).Root?.Elements(OpcRelationships.Namespace + "Relationship").Any(rel =>
                (string?)rel.Attribute("TargetMode") != "External"
                && ((string?)rel.Attribute("Type"))?.EndsWith("/package", StringComparison.Ordinal) == true
                && (string?)rel.Attribute("Target") is { } target
                && "/" + OpcPathHelper.ResolveRelationshipTargetZipPath(ownerDirectory, target) == workbookPath) == true;
        }
        catch (Exception ex) when (ex is IOException or XmlException or ArgumentException)
        {
            return true;
        }
    }

    private static bool TryRange(string? formula, out List<(string Sheet, string Cell)> cells, bool allowRectangle = false)
    {
        cells = [];
        if (string.IsNullOrWhiteSpace(formula) || formula.Length > 1024)
            return false;
        var bang = formula.LastIndexOf('!');
        if (bang <= 0)
            return false;
        var sheet = formula[..bang];
        if (sheet.StartsWith('\'') && sheet.EndsWith('\'') && sheet.Length >= 2)
            sheet = sheet[1..^1].Replace("''", "'", StringComparison.Ordinal);
        if (sheet.Contains('[') || sheet.Contains(']'))
            return false;
        sheet = sheet.ToUpperInvariant();
        var range = formula[(bang + 1)..].Split(':');
        if (range.Length is < 1 or > 2 || !TryCell(range[0], out var first) || !TryCell(range[^1], out var last)
            || last.Column < first.Column || last.Row < first.Row
            || !allowRectangle && first.Column != last.Column && first.Row != last.Row
            || (long)(last.Column - first.Column + 1) * (last.Row - first.Row + 1) > 100_000)
            return false;
        for (var row = first.Row; row <= last.Row; row++)
            for (var column = first.Column; column <= last.Column; column++)
                cells.Add((sheet, ColumnName(column) + row.ToString(CultureInfo.InvariantCulture)));
        return true;
    }

    private static bool TryCell(string text, out (int Column, int Row) cell)
    {
        var match = Regex.Match(text, @"^\$?([A-Za-z]{1,3})\$?([0-9]{1,7})$", RegexOptions.CultureInvariant);
        cell = default;
        if (!match.Success || !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var row)
            || row is < 1 or > 1048576)
            return false;
        var column = 0;
        foreach (var ch in match.Groups[1].Value.ToUpperInvariant())
            column = column * 26 + ch - 'A' + 1;
        cell = (column, row);
        return column <= 16384;
    }

    private static string ColumnName(int column)
    {
        var name = "";
        while (column > 0)
        {
            column--;
            name = (char)('A' + column % 26) + name;
            column /= 26;
        }
        return name;
    }

    private static bool TryUpdateWorkbook(byte[] bytes, Dictionary<(string Sheet, string Cell), CellValue> edits, out byte[] result,
        bool allowNewRows = false)
    {
        result = [];
        if (bytes.Length > 32 * 1024 * 1024)
            return false;
        using var input = new MemoryStream(bytes, writable: false);
        using var archive = new ZipArchive(input, ZipArchiveMode.Read);
        WorkbookOpenSizeGuard.EnsureArchiveWithinLimits(archive, 128 * 1024 * 1024);
        var rootRel = OpcRelationships.Load(archive, "_rels/.rels")
            .FirstOrDefault(r => !r.IsExternal && r.Type.EndsWith("/officeDocument", StringComparison.Ordinal));
        if (string.IsNullOrEmpty(rootRel.Target))
            return false;
        var workbookPath = OpcPathHelper.ResolveRelationshipTargetZipPath(archive, "", rootRel.Target);
        var workbook = OpcXml.LoadXmlOrNull(archive, workbookPath)?.Root;
        if (workbook?.Name != S + "workbook")
            return false;
        var rels = OpcRelationships.Load(archive, OpcPathHelper.GetRelationshipPartPath(workbookPath));
        var changed = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in edits.GroupBy(e => e.Key.Sheet, StringComparer.OrdinalIgnoreCase))
        {
            var sheet = workbook.Element(S + "sheets")?.Elements(S + "sheet")
                .FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), group.Key, StringComparison.OrdinalIgnoreCase));
            var rel = rels.FirstOrDefault(r => r.Id == (string?)sheet?.Attribute(R + "id")
                && !r.IsExternal && r.Type.EndsWith("/worksheet", StringComparison.Ordinal));
            if (string.IsNullOrEmpty(rel.Target))
                return false;
            var path = OpcPathHelper.ResolveRelationshipTargetZipPath(archive, OpcPathHelper.GetDirectoryName(workbookPath), rel.Target);
            var sheetXml = OpcXml.LoadXmlOrNull(archive, path);
            var cells = sheetXml?.Root?.Element(S + "sheetData")?.Descendants(S + "c")
                .Where(e => e.Attribute("r") is not null)
                .ToDictionary(e => (string)e.Attribute("r")!, StringComparer.OrdinalIgnoreCase);
            if (cells is null)
                return false;
            if (allowNewRows && sheetXml!.Root!.Element(S + "tableParts") is not null)
                return false;
            // Changing a merged category region requires rewriting its merge geometry.
            foreach (var merge in sheetXml!.Root!.Element(S + "mergeCells")?.Elements(S + "mergeCell") ?? [])
            {
                var range = (string?)merge.Attribute("ref");
                if (!TryRange(group.Key + "!" + range, out var mergedCells, allowRectangle: true)
                    || mergedCells.Any(cell => edits.ContainsKey(cell)))
                    return false;
            }
            foreach (var edit in group)
            {
                if (!cells.TryGetValue(edit.Key.Cell, out var cell))
                {
                    if (!edit.Value.RequireMissing || !TryCell(edit.Key.Cell, out var address))
                        return false;
                    var row = sheetXml!.Root!.Element(S + "sheetData")!.Elements(S + "row")
                        .SingleOrDefault(r => (string?)r.Attribute("r") == address.Row.ToString(CultureInfo.InvariantCulture));
                    if (row is null)
                    {
                        if (!allowNewRows) return false;
                        row = new XElement(S + "row", new XAttribute("r", address.Row));
                        var nextRow = sheetXml.Root.Element(S + "sheetData")!.Elements(S + "row")
                            .FirstOrDefault(r => (int?)r.Attribute("r") > address.Row);
                        if (nextRow is null) sheetXml.Root.Element(S + "sheetData")!.Add(row);
                        else nextRow.AddBeforeSelf(row);
                    }
                    if (allowNewRows) row.SetAttributeValue("spans", null);
                    cell = new XElement(S + "c", new XAttribute("r", edit.Key.Cell));
                    var next = row.Elements(S + "c").FirstOrDefault(c =>
                        TryCell((string?)c.Attribute("r") ?? "", out var other) && other.Column > address.Column);
                    if (next is null) row.Add(cell);
                    else next.AddBeforeSelf(cell);
                    cells.Add(edit.Key.Cell, cell);
                }
                else if (edit.Value.RequireMissing)
                    return false;
                if (edit.Value.Number is { } number)
                {
                    if (allowNewRows && edit.Value.RequireMissing)
                    {
                        cell.Add(new XElement(S + "v", number.ToString("R", CultureInfo.InvariantCulture)));
                        continue;
                    }
                    if (cell.Element(S + "v") is not { } value || (string?)cell.Attribute("t") is not (null or "n"))
                        return false;
                    if (double.TryParse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var old) && old == number)
                        continue;
                    cell.Element(S + "f")?.Remove();
                    value.Value = number.ToString("R", CultureInfo.InvariantCulture);
                    continue;
                }
                if ((string?)cell.Attribute("t") is not (null or "s" or "str" or "inlineStr"))
                    return false;
                cell.Element(S + "f")?.Remove();
                cell.Elements().Where(e => e.Name == S + "v" || e.Name == S + "is").Remove();
                if (edit.Value.Text is null)
                {
                    cell.SetAttributeValue("t", null);
                    continue;
                }
                cell.SetAttributeValue("t", "inlineStr");
                cell.Add(new XElement(S + "is", new XElement(S + "t",
                    new XAttribute(XNamespace.Xml + "space", "preserve"), edit.Value.Text ?? string.Empty)));
            }
            if (allowNewRows && sheetXml!.Root!.Element(S + "dimension")?.Attribute("ref") is { } dimension)
            {
                var ends = dimension.Value.Split(':');
                if (ends.Length is < 1 or > 2 || !TryCell(ends[0], out var first) || !TryCell(ends[^1], out var last))
                    return false;
                foreach (var change in group)
                {
                    if (!TryCell(change.Key.Cell, out var address)) return false;
                    first = (Math.Min(first.Column, address.Column), Math.Min(first.Row, address.Row));
                    last = (Math.Max(last.Column, address.Column), Math.Max(last.Row, address.Row));
                }
                dimension.Value = ColumnName(first.Column) + first.Row.ToString(CultureInfo.InvariantCulture) + ":"
                    + ColumnName(last.Column) + last.Row.ToString(CultureInfo.InvariantCulture);
            }
            changed[path] = Save(sheetXml!);
        }

        // Edited inputs can invalidate cached formulas and the old calculation chain.
        var calc = workbook.Element(S + "calcPr");
        if (calc is null)
        {
            calc = new XElement(S + "calcPr");
            var successor = workbook.Elements().FirstOrDefault(e => e.Name.Namespace == S
                && e.Name.LocalName is "oleSize" or "customWorkbookViews" or "pivotCaches"
                    or "smartTagPr" or "smartTagTypes" or "webPublishing" or "fileRecoveryPr" or "webPublishObjects" or "extLst");
            if (successor is null) workbook.Add(calc);
            else successor.AddBeforeSelf(calc);
        }
        calc.SetAttributeValue("fullCalcOnLoad", "1");
        changed[workbookPath] = Save(workbook.Document!);
        var chainRels = rels.Where(r => !r.IsExternal && r.Type.EndsWith("/calcChain", StringComparison.Ordinal)).ToArray();
        if (chainRels.Length > 0)
        {
            var relPath = OpcPathHelper.GetRelationshipPartPath(workbookPath);
            var relXml = OpcXml.LoadXmlOrNull(archive, relPath);
            var types = OpcXml.LoadXmlOrNull(archive, "[Content_Types].xml");
            if (relXml?.Root is null || types?.Root is null)
                return false;
            foreach (var chain in chainRels)
            {
                var path = OpcPathHelper.ResolveRelationshipTargetZipPath(archive, OpcPathHelper.GetDirectoryName(workbookPath), chain.Target);
                removed.Add(path);
                relXml.Root.Elements(OpcRelationships.Namespace + "Relationship")
                    .Where(e => (string?)e.Attribute("Id") == chain.Id).Remove();
                types.Root.Elements().Where(e => string.Equals(((string?)e.Attribute("PartName"))?.TrimStart('/'), path,
                    StringComparison.OrdinalIgnoreCase)).Remove();
            }
            changed[relPath] = Save(relXml);
            changed["[Content_Types].xml"] = Save(types);
        }
        using var output = new MemoryStream();
        using (var destination = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var entry in archive.Entries)
            {
                if (removed.Contains(entry.FullName))
                    continue;
                var copy = destination.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                copy.LastWriteTime = entry.LastWriteTime;
                using var target = copy.Open();
                if (changed.TryGetValue(entry.FullName, out var replacement))
                    target.Write(replacement);
                else
                {
                    using var source = entry.Open();
                    source.CopyTo(target);
                }
            }
        result = output.ToArray();
        return true;
    }

    private static XDocument Load(byte[] bytes) => OpcXml.LoadXml(new MemoryStream(bytes), LoadOptions.PreserveWhitespace);

    private static byte[] Save(XDocument document)
    {
        using var stream = new MemoryStream();
        document.Save(stream, SaveOptions.DisableFormatting);
        return stream.ToArray();
    }
}
