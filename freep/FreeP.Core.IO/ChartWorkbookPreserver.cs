using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Opc;
using FreeP.Core.Model;

namespace FreeP.Core.IO;

/// <summary>
/// Updates direct chart ranges in an imported workbook without rebuilding its other
/// sheets, styles, formulas or package parts. Unsupported edits fail closed.
/// </summary>
internal static class ChartWorkbookPreserver
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly Regex RangePattern = new(
        @"^(?<sheet>'(?:[^']|'')+'|[A-Za-z_][A-Za-z0-9_.]*)!\$?(?<c1>[A-Za-z]{1,3})\$?(?<r1>[1-9][0-9]*)(?::\$?(?<c2>[A-Za-z]{1,3})\$?(?<r2>[1-9][0-9]*))?$",
        RegexOptions.CultureInvariant);
    private static readonly Regex CellPattern = new(@"^(?<col>[A-Z]{1,3})(?<row>[1-9][0-9]*)$",
        RegexOptions.CultureInvariant);

    private sealed record CellRange(string Sheet, IReadOnlyList<string> Cells);
    private sealed record CacheValue(string Text, bool Numeric);
    private sealed record CellUpdate(CacheValue? Before, CacheValue? After, string Generated);

    public static bool TryUpdate(byte[] source, XDocument sourceChart, XDocument chartDoc, ChartShape chart,
        XDocument generatedSheet, out byte[] updated) =>
        TryUpdate(source, sourceChart, chartDoc, chart, generatedSheet, out updated, out _);

    /// <param name="layoutChanged">
    /// True when the edit no longer maps cell-for-cell onto the source workbook's ranges (rows or
    /// series added or removed, or a range that is not a plain cell reference). Nothing in the source
    /// workbook is judged unsafe to touch in that case, so the caller writes a fresh workbook from the
    /// chart data instead of refusing the save; the embedded workbook's other sheets and formatting are
    /// not carried over. Every other refusal (shared, dependent or array formulas, conflicting shared
    /// ranges, duplicate series identity) leaves this false and must stay a refusal.
    /// </param>
    public static bool TryUpdate(byte[] source, XDocument sourceChart, XDocument chartDoc, ChartShape chart,
        XDocument generatedSheet, out byte[] updated, out bool layoutChanged)
    {
        updated = [];
        layoutChanged = false;
        if (source.Length == 0 || source.Length > 128 * 1024 * 1024)
            return false;

        try
        {
            var generatedCells = generatedSheet.Descendants(S + "c")
                .ToDictionary(c => (string)c.Attribute("r")!, StringComparer.OrdinalIgnoreCase);
            var formulaUpdates = new List<(XElement Formula, string Reference)>();
            var cells = new Dictionary<(string Sheet, string Address), CellUpdate>();
            var mappedFormulas = new HashSet<XElement>();
            var sourceSeries = sourceChart.Descendants(C + "ser").ToLookup(s =>
                int.TryParse((string?)s.Element(C + "idx")?.Attribute("val"), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int index) ? (int?)index : null);

            foreach (var series in chartDoc.Descendants(C + "ser"))
            {
                if (!int.TryParse((string?)series.Element(C + "idx")?.Attribute("val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) ||
                    index < 0 || index >= chart.Series.Count)
                    return false;
                var modelSeries = chart.Series[index];
                if (modelSeries.SourceSeriesIndex is not { } sourceIndex || sourceIndex < 0)
                    return false;
                var refs = modelSeries.FormulaReferences;
                var matching = sourceSeries[sourceIndex].ToArray();
                if (matching.Length != 1) return false;
                foreach (var (role, original) in new (string, string?)[]
                {
                    ("tx", refs.SeriesName), ("cat", refs.Category), ("val", refs.Values),
                    ("xVal", refs.XValues), ("yVal", refs.YValues), ("bubbleSize", refs.BubbleSizes)
                })
                {
                    var formulas = series.Element(C + role)?.Descendants(C + "f").ToArray() ?? [];
                    if (formulas.Length == 0) continue;
                    if (formulas.Length != 1 || !TryRange(formulas[0].Value, out var from) ||
                        !TryRange(original, out var to) || from.Sheet != "ChartData" ||
                        from.Cells.Count != to.Cells.Count)
                    {
                        layoutChanged = true;
                        return false;
                    }

                    var sourceRole = matching[0].Element(C + role);
                    var generatedRole = series.Element(C + role);
                    var sourceFormulas = sourceRole?.Descendants(C + "f").ToArray() ?? [];
                    if (sourceFormulas.Length != 1 || sourceFormulas[0].Value != original ||
                        (sourceRole!.Descendants(C + "numCache").Any() !=
                         generatedRole!.Descendants(C + "numCache").Any()) ||
                        !TryCache(sourceRole, to.Cells.Count, out var before) ||
                        !TryCache(generatedRole, from.Cells.Count, out var after))
                        return false;
                    for (int i = 0; i < from.Cells.Count; i++)
                    {
                        var key = (to.Sheet.ToUpperInvariant(), to.Cells[i]);
                        before.TryGetValue(i, out var oldValue);
                        after.TryGetValue(i, out var newValue);
                        var update = new CellUpdate(oldValue, newValue, from.Cells[i]);
                        // Shared X ranges are safe when all references agree on the value.
                        if (cells.TryGetValue(key, out var previous) &&
                            (previous.Before != oldValue || previous.After != newValue))
                            return false;
                        cells[key] = update;
                    }
                    mappedFormulas.Add(formulas[0]);
                    formulaUpdates.Add((formulas[0], original!));
                }
            }

            if (formulaUpdates.Count == 0 || chartDoc.Descendants(C + "f")
                .Any(f => f.Value.StartsWith("ChartData!", StringComparison.Ordinal) && !mappedFormulas.Contains(f)))
                return false;

            using var buffer = new MemoryStream();
            buffer.Write(source);
            buffer.Position = 0;
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
            {
                if (zip.Entries.Any(e => e.FullName.StartsWith("_xmlsignatures/", StringComparison.OrdinalIgnoreCase)))
                    return false;
                var contentTypes = ReadXml(zip, "[Content_Types].xml");
                if (contentTypes?.Root is null || contentTypes.Root.Elements().Any(e =>
                        ((string?)e.Attribute("ContentType"))?.Contains("macroEnabled", StringComparison.OrdinalIgnoreCase) == true ||
                        ((string?)e.Attribute("ContentType"))?.Contains("vbaProject", StringComparison.OrdinalIgnoreCase) == true) ||
                    zip.Entries.Any(e => e.FullName.Contains("vbaProject", StringComparison.OrdinalIgnoreCase)))
                    return false;
                var workbook = ReadXml(zip, "xl/workbook.xml");
                var rels = ReadXml(zip, "xl/_rels/workbook.xml.rels");
                if (workbook?.Root is null || rels is null) return false;
                var sharedStrings = ReadXml(zip, "xl/sharedStrings.xml")?.Root?.Elements(S + "si")
                    .Select(ReadString).ToArray() ?? [];
                var relationships = OpcRelationships.Load(rels);
                var sheetPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var sheet in workbook.Descendants(S + "sheet"))
                {
                    string? name = (string?)sheet.Attribute("name");
                    string? id = (string?)sheet.Attribute(R + "id");
                    var matches = relationships.Where(r => r.Id == id && !r.IsExternal).ToArray();
                    if (name is null || matches.Length != 1) return false;
                    if (!matches[0].Type.EndsWith("/worksheet", StringComparison.Ordinal)) continue;
                    if (!sheetPaths.TryAdd(name, OpcPathHelper.ResolveRelationshipTargetZipPath("xl", matches[0].Target)))
                        return false;
                }

                var changedSheets = new List<(string Path, XDocument Document)>();
                bool hasEdits = cells.Values.Any(c => c.Before != c.After);
                foreach (var group in cells.GroupBy(p => p.Key.Sheet))
                {
                    if (!sheetPaths.TryGetValue(group.Key, out var path) || ReadXml(zip, path) is not { } sheet ||
                        sheet.Root?.Element(S + "sheetData") is not { } data)
                        return false;
                    var targets = group.ToDictionary(p => p.Key.Address, p => p.Value, StringComparer.OrdinalIgnoreCase);
                    if (hasEdits && !CanEditFormulaOwnership(data, targets))
                        return false;
                    if (!targets.Values.Any(v => v.Before != v.After)) continue;
                    var rows = new Dictionary<int, XElement>();
                    foreach (var row in data.Elements(S + "row"))
                    {
                        if (!int.TryParse((string?)row.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || !rows.TryAdd(n, row))
                            return false;
                    }
                    var existing = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
                    foreach (var cell in data.Descendants(S + "c"))
                    {
                        if ((string?)cell.Attribute("r") is not { } address || !existing.TryAdd(address, cell))
                            return false;
                    }

                    foreach (var item in group)
                    {
                        if (item.Value.Before == item.Value.After) continue;
                        string address = item.Key.Address;
                        if (!TryCell(address, out int col, out int rowNumber)) return false;
                        if (!existing.TryGetValue(address, out var cell))
                        {
                            if (!rows.TryGetValue(rowNumber, out var row))
                            {
                                row = new XElement(S + "row", new XAttribute("r", rowNumber));
                                var next = data.Elements(S + "row").FirstOrDefault(r =>
                                    int.Parse((string)r.Attribute("r")!, CultureInfo.InvariantCulture) > rowNumber);
                                if (next is null) data.Add(row); else next.AddBeforeSelf(row);
                                rows.Add(rowNumber, row);
                            }
                            cell = new XElement(S + "c", new XAttribute("r", address));
                            var nextCell = row.Elements(S + "c").FirstOrDefault(c =>
                                TryCell((string?)c.Attribute("r"), out int cCol, out _) && cCol > col);
                            if (nextCell is null) row.Add(cell); else nextCell.AddBeforeSelf(cell);
                            existing.Add(address, cell);
                        }
                        if (!MatchesCache(cell, item.Value.Before, sharedStrings))
                            return false;
                        generatedCells.TryGetValue(item.Value.Generated, out var replacement);
                        if (!MatchesCache(replacement ?? new XElement(S + "c"), item.Value.After, []))
                            return false;
                        if (cell.Element(S + "f") is { } formula)
                        {
                            // Shared, array and data-table formulas cannot be replaced in isolation.
                            if (((string?)formula.Attribute("t") is { } type && type != "normal") ||
                                formula.Attribute("ref") is not null || formula.Attribute("si") is not null ||
                                zip.GetEntry("xl/calcChain.xml") is not null ||
                                relationships.Any(r => r.Type.EndsWith("/calcChain", StringComparison.Ordinal)))
                                return false;
                            formula.Remove();
                        }
                        cell.SetAttributeValue("t", (string?)replacement?.Attribute("t"));
                        cell.Elements().Where(e => e.Name == S + "v" || e.Name == S + "is").Remove();
                        if (replacement is not null)
                        {
                            var content = replacement.Elements().Where(e => e.Name == S + "v" || e.Name == S + "is")
                                .Select(e => new XElement(e)).ToArray();
                            cell.AddFirst(content);
                        }
                    }
                    changedSheets.Add((path, sheet));
                }
                foreach (var (path, sheet) in changedSheets)
                {
                    zip.GetEntry(path)!.Delete();
                    using var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
                    Free.Shared.IO.XmlTextSanitizer.SanitizeInPlace(sheet);
                    sheet.Save(stream, SaveOptions.DisableFormatting);
                }
                if (cells.Values.Any(c => c.Before != c.After))
                {
                    var calc = workbook.Root.Element(S + "calcPr");
                    if (calc is null)
                    {
                        calc = new XElement(S + "calcPr");
                        if (workbook.Root.Element(S + "extLst") is { } ext) ext.AddBeforeSelf(calc);
                        else workbook.Root.Add(calc);
                    }
                    calc.SetAttributeValue("calcMode", "auto");
                    calc.SetAttributeValue("fullCalcOnLoad", "1");
                    calc.SetAttributeValue("forceFullCalc", "1");
                    zip.GetEntry("xl/workbook.xml")!.Delete();
                    using var stream = zip.CreateEntry("xl/workbook.xml", CompressionLevel.Optimal).Open();
                    Free.Shared.IO.XmlTextSanitizer.SanitizeInPlace(workbook);
                    workbook.Save(stream, SaveOptions.DisableFormatting);
                }
            }
            updated = buffer.ToArray();
            foreach (var (formula, reference) in formulaUpdates) formula.Value = reference;
            return true;
        }
        catch (Exception ex) when (ex is IOException or XmlException or ArgumentException or OverflowException ||
                                   ex is InvalidDataException)
        {
            return false;
        }
    }

    private static bool CanEditFormulaOwnership(XElement data, IReadOnlyDictionary<string, CellUpdate> targets)
    {
        // Array, shared and data-table followers may have no formula element of
        // their own. Inspect every anchor before touching any chart cell.
        foreach (var cell in data.Descendants(S + "c"))
        {
            string? address = (string?)cell.Attribute("r");
            if (address is null) return false;
            if (targets.ContainsKey(address) && (cell.Attribute("cm") is not null || cell.Attribute("vm") is not null))
                return false;
            foreach (var formula in cell.Elements(S + "f"))
            {
                string? type = (string?)formula.Attribute("t");
                string? range = (string?)formula.Attribute("ref");
                if (range is not null)
                {
                    if (!TryFormulaBounds(range, out var first, out var last)) return false;
                    foreach (var targetAddress in targets.Keys)
                    {
                        if (!TryCell(targetAddress, out int col, out int row)) return false;
                        if (col >= first.Col && col <= last.Col && row >= first.Row && row <= last.Row)
                            return false;
                    }
                }
                else if (type is not (null or "normal") || formula.Attribute("si") is not null)
                    return false;
                else if (targets.TryGetValue(address, out var targetUpdate) && targetUpdate.Before == targetUpdate.After)
                {
                    // Its cached chart point may depend on the edited cell. A
                    // workbook recalc flag cannot update the PPTX chart cache.
                    return false;
                }
            }
        }
        return true;
    }

    private static bool TryFormulaBounds(string range, out (int Col, int Row) first, out (int Col, int Row) last)
    {
        first = last = default;
        var parts = range.Split(':');
        if (parts.Length is < 1 or > 2) return false;
        static bool Parse(string value, out int col, out int row)
        {
            col = row = 0;
            if (!Regex.IsMatch(value, @"^\$?[A-Z]{1,3}\$?[1-9][0-9]*$", RegexOptions.CultureInvariant))
                return false;
            return TryCell(value.Replace("$", "", StringComparison.Ordinal), out col, out row);
        }
        if (!Parse(parts[0], out int c1, out int r1) ||
            !Parse(parts[^1], out int c2, out int r2) || c2 < c1 || r2 < r1) return false;
        first = (c1, r1);
        last = (c2, r2);
        return true;
    }

    private static string ReadString(XElement element) => string.Concat(
        element.Elements(S + "t").Concat(element.Elements(S + "r").Elements(S + "t"))
            .Select(t => t.Value));

    private static bool TryCache(XElement? role, int count, out Dictionary<int, CacheValue> values)
    {
        values = new();
        var caches = role?.Descendants().Where(e => e.Name == C + "numCache" || e.Name == C + "strCache").ToArray();
        if (caches?.Length != 1) return false;
        var cache = caches[0];
        bool numeric = cache.Name == C + "numCache";
        foreach (var point in cache.Elements(C + "pt"))
        {
            if (!int.TryParse((string?)point.Attribute("idx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) || index < 0 || index >= count ||
                (string?)point.Element(C + "v") is not { } value)
                return false;
            if (numeric)
            {
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ||
                    !double.IsFinite(number)) return false;
                value = number.ToString("R", CultureInfo.InvariantCulture);
            }
            if (!values.TryAdd(index, new(value, numeric))) return false;
        }
        return true;
    }

    private static bool MatchesCache(XElement cell, CacheValue? expected, IReadOnlyList<string> sharedStrings)
    {
        string? type = (string?)cell.Attribute("t");
        string? value = (string?)cell.Element(S + "v");
        if (expected is null)
            return value is null && cell.Element(S + "is") is null && cell.Element(S + "f") is null;
        if (!expected.Numeric)
        {
            string? existing = type switch
            {
                "inlineStr" when cell.Element(S + "is") is { } inline => ReadString(inline),
                "s" when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) && index >= 0 && index < sharedStrings.Count => sharedStrings[index],
                "str" => value,
                _ => null
            };
            return existing == expected.Text;
        }
        return (type is null or "n") &&
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double oldNumber) &&
            double.TryParse(expected.Text, NumberStyles.Float,
                CultureInfo.InvariantCulture, out double newNumber) && oldNumber == newNumber;
    }

    private static XDocument? ReadXml(ZipArchive zip, string path)
    {
        var entry = zip.GetEntry(path);
        if (entry is null || entry.Length > 32 * 1024 * 1024) return null;
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, Free.Shared.Opc.SecureXmlReaderSettings.Create());
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static bool TryRange(string? formula, out CellRange range)
    {
        range = null!;
        if (string.IsNullOrEmpty(formula) || formula.Length > 1024) return false;
        var match = RangePattern.Match(formula);
        if (!match.Success) return false;
        string sheet = match.Groups["sheet"].Value;
        if (sheet.StartsWith('[') || sheet.Contains('[') || sheet.Contains(']')) return false;
        if (sheet.StartsWith('\'')) sheet = sheet[1..^1].Replace("''", "'", StringComparison.Ordinal);
        if (!TryCell(match.Groups["c1"].Value.ToUpperInvariant() + match.Groups["r1"].Value, out int c1, out int r1))
            return false;
        int c2 = c1, r2 = r1;
        if (match.Groups["c2"].Success &&
            !TryCell(match.Groups["c2"].Value.ToUpperInvariant() + match.Groups["r2"].Value, out c2, out r2))
            return false;
        if (c2 < c1 || r2 < r1 || (c1 != c2 && r1 != r2) || Math.Max(c2 - c1, r2 - r1) >= 100000)
            return false;
        var addresses = new List<string>();
        for (int r = r1; r <= r2; r++)
            for (int c = c1; c <= c2; c++)
                addresses.Add(EmbeddedChartWorkbookPackage.ColumnName(c) + r.ToString(CultureInfo.InvariantCulture));
        range = new(sheet, addresses);
        return true;
    }

    private static bool TryCell(string? address, out int column, out int row)
    {
        column = row = 0;
        if (address is null) return false;
        var match = CellPattern.Match(address);
        if (!match.Success || !int.TryParse(match.Groups["row"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out row) || row > 1048576) return false;
        foreach (char ch in match.Groups["col"].Value) column = column * 26 + ch - 'A' + 1;
        return column <= 16384;
    }
}
