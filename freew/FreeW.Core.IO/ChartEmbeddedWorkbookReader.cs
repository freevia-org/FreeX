using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Opc;

namespace FreeW.Core.IO;

/// <summary>Reads simple chart references from the chart's internal workbook when no cache is available.</summary>
internal sealed class ChartEmbeddedWorkbookReader(ZipArchive package, string chartPath, XElement chartSpace) : IDisposable
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace S = EmbeddedChartWorkbookPackage.SpreadsheetNamespace;
    private const int MaxPoints = 100_000;
    private const long MaxWorkbookBytes = 32 * 1024 * 1024;
    private const long MaxXmlCharacters = 32 * 1024 * 1024;
    private readonly Dictionary<string, string> _sheets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, string?>> _cells = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private string[] _strings = [];
    private MemoryStream? _buffer;
    private ZipArchive? _workbook;
    private bool _attempted;

    public List<string?>? Read(string? formula)
    {
        var rows = ReadRange(formula, allowRectangle: false);
        return rows?.SelectMany(row => row).ToList();
    }

    public List<List<string?>>? ReadCategoryLevels(string? formula)
    {
        var rows = ReadRange(formula, allowRectangle: true);
        if (rows is null || rows.Count == 0 || rows[0].Count > 17)
            return null;
        var levels = new List<List<string?>>();
        for (var column = rows[0].Count - 1; column >= 0; column--)
        {
            var level = new List<string?>();
            string? previous = null;
            foreach (var row in rows)
            {
                var value = row[column];
                // Repeated parent cells describe a continuing group, not a new boundary.
                level.Add(levels.Count > 0 && value == previous ? null : value);
                previous = value;
            }
            levels.Add(level);
        }
        return levels;
    }

    private List<List<string?>>? ReadRange(string? formula, bool allowRectangle)
    {
        if (string.IsNullOrWhiteSpace(formula) || formula.Length > 1024 || !EnsureWorkbook())
            return null;
        var reference = formula.Trim().TrimStart('=');
        if (_names.TryGetValue(reference, out var named))
            reference = named.Trim().TrimStart('=');
        var bang = reference.LastIndexOf('!');
        if (bang <= 0 || bang == reference.Length - 1)
            return null;
        var sheet = reference[..bang];
        if (sheet.StartsWith('\'') && sheet.EndsWith('\'') && sheet.Length >= 2)
            sheet = sheet[1..^1].Replace("''", "'", StringComparison.Ordinal);
        if (sheet.Contains('[') || sheet.Contains(']') || !_sheets.TryGetValue(sheet, out var sheetPath))
            return null;
        var range = reference[(bang + 1)..].Split(':');
        if (range.Length is < 1 or > 2 || !TryCell(range[0], out var first)
            || !TryCell(range[^1], out var last) || last.Column < first.Column || last.Row < first.Row
            || (!allowRectangle && first.Column != last.Column && first.Row != last.Row)
            || (long)(last.Column - first.Column + 1) * (last.Row - first.Row + 1) > MaxPoints)
            return null;
        try
        {
            if (!_cells.TryGetValue(sheetPath, out var cells))
            {
                var root = LoadXml(_workbook!, sheetPath)?.Root;
                if (root is null)
                    return null;
                cells = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                foreach (var cell in root.Element(S + "sheetData")?.Descendants(S + "c") ?? [])
                {
                    if (cell.Attribute("r")?.Value is { } address)
                        cells[address] = CellValue(cell);
                }
                _cells[sheetPath] = cells;
            }
            var rows = new List<List<string?>>();
            for (var row = first.Row; row <= last.Row; row++)
            {
                var values = new List<string?>();
                for (var column = first.Column; column <= last.Column; column++)
                {
                    cells.TryGetValue(ColumnName(column) + row.ToString(CultureInfo.InvariantCulture), out var value);
                    values.Add(value);
                }
                rows.Add(values);
            }
            return rows;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or XmlException)
        {
            return null;
        }
    }

    private string? CellValue(XElement cell)
    {
        var value = cell.Element(S + "v")?.Value;
        return (string?)cell.Attribute("t") switch
        {
            "s" => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                && index < _strings.Length ? _strings[index] : null,
            "inlineStr" => TextOf(cell.Element(S + "is")),
            "e" => null,
            _ => value
        };
    }

    private static string TextOf(XElement? element) => string.Concat(
        element?.Elements().Where(e => e.Name == S + "t" || e.Name == S + "r")
            .Select(e => e.Name == S + "t" ? e.Value : e.Element(S + "t")?.Value) ?? []);

    private bool EnsureWorkbook()
    {
        if (_attempted)
            return _workbook is not null;
        _attempted = true;
        try
        {
            var id = (string?)chartSpace.Element(C + "externalData")?.Attribute(R + "id");
            if (id is null)
                return false;
            var rel = OpcRelationships.Load(package, OpcPathHelper.GetRelationshipPartPath(chartPath))
                .FirstOrDefault(r => r.Id == id && !r.IsExternal && r.Type.EndsWith("/package", StringComparison.Ordinal));
            if (string.IsNullOrEmpty(rel.Target))
                return false;
            var path = OpcPathHelper.ResolveRelationshipTargetZipPath(package, OpcPathHelper.GetDirectoryName(chartPath), rel.Target);
            var entry = OpcPathHelper.FindEntry(package, path);
            if (entry is null || entry.Length > MaxWorkbookBytes)
                return false;
            _buffer = new MemoryStream();
            using (var stream = entry.Open())
                WorkbookOpenSizeGuard.CopyToWithLimit(stream, _buffer, MaxWorkbookBytes,
                    _ => new InvalidDataException("Embedded chart workbook exceeds the size limit."));
            _buffer.Position = 0;
            var workbook = new ZipArchive(_buffer, ZipArchiveMode.Read, leaveOpen: true);
            try
            {
                WorkbookOpenSizeGuard.EnsureArchiveWithinLimits(workbook, 128 * 1024 * 1024);
                var rootRel = OpcRelationships.Load(workbook, "_rels/.rels")
                    .FirstOrDefault(r => !r.IsExternal && r.Type.EndsWith("/officeDocument", StringComparison.Ordinal));
                if (string.IsNullOrEmpty(rootRel.Target))
                    return false;
                var workbookPath = OpcPathHelper.ResolveRelationshipTargetZipPath(workbook, "", rootRel.Target);
                var root = LoadXml(workbook, workbookPath)?.Root;
                if (root?.Name != S + "workbook")
                    return false;
                var rels = OpcRelationships.Load(workbook, OpcPathHelper.GetRelationshipPartPath(workbookPath));
                var directory = OpcPathHelper.GetDirectoryName(workbookPath);
                foreach (var sheet in root.Element(S + "sheets")?.Elements(S + "sheet") ?? [])
                {
                    var name = (string?)sheet.Attribute("name");
                    var sheetRel = rels.FirstOrDefault(r => r.Id == (string?)sheet.Attribute(R + "id")
                        && !r.IsExternal && r.Type.EndsWith("/worksheet", StringComparison.Ordinal));
                    if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(sheetRel.Target))
                        _sheets.TryAdd(name, OpcPathHelper.ResolveRelationshipTargetZipPath(workbook, directory, sheetRel.Target));
                }
                foreach (var name in root.Element(S + "definedNames")?.Elements(S + "definedName") ?? [])
                    if (name.Attribute("localSheetId") is null && (string?)name.Attribute("name") is { } key)
                        _names.TryAdd(key, name.Value);
                var stringsRel = rels.FirstOrDefault(r => !r.IsExternal && r.Type.EndsWith("/sharedStrings", StringComparison.Ordinal));
                if (!string.IsNullOrEmpty(stringsRel.Target))
                {
                    var stringsPath = OpcPathHelper.ResolveRelationshipTargetZipPath(workbook, directory, stringsRel.Target);
                    _strings = (LoadXml(workbook, stringsPath)?.Root?.Elements(S + "si") ?? [])
                        .Select(TextOf).ToArray();
                }
                _workbook = workbook;
                return true;
            }
            finally
            {
                if (_workbook is null)
                    workbook.Dispose();
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or XmlException
            or WorkbookTooLargeException or WorkbookInvalidException)
        {
            return false;
        }
    }

    private static XDocument? LoadXml(ZipArchive archive, string path) =>
        OpcPathHelper.FindEntry(archive, path) is { } entry ? OpcXml.LoadXml(entry, MaxXmlCharacters) : null;

    private static bool TryCell(string text, out (int Column, int Row) cell)
    {
        cell = default;
        var i = 0;
        if (i < text.Length && text[i] == '$') i++;
        var column = 0;
        while (i < text.Length && char.ToUpperInvariant(text[i]) is >= 'A' and <= 'Z')
        {
            column = column * 26 + char.ToUpperInvariant(text[i++]) - 'A' + 1;
            if (column > 16384) return false;
        }
        if (i < text.Length && text[i] == '$') i++;
        if (column == 0 || !int.TryParse(text.AsSpan(i), NumberStyles.None, CultureInfo.InvariantCulture, out var row)
            || row is < 1 or > 1048576)
            return false;
        cell = (column, row);
        return true;
    }

    private static string ColumnName(int column)
    {
        var result = string.Empty;
        while (column > 0)
        {
            column--;
            result = (char)('A' + column % 26) + result;
            column /= 26;
        }
        return result;
    }

    public void Dispose()
    {
        _workbook?.Dispose();
        _buffer?.Dispose();
    }
}
