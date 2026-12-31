using System.IO.Compression;
using System.Xml.Linq;

namespace FreeX.Core.IO;

/// <summary>
/// Excel asks to repair a workbook whose calculation chain names a cell that holds no formula
/// ("Removed Records: Formula from /xl/calcChain.xml part"). After a recalculation the chain written
/// for the model can list such cells: the results of a spill that FreeX worked out again, for one.
/// The chain is only a hint that Excel rebuilds, so a chain that does not match the sheets is left
/// out, with its relationship and content type.
/// </summary>
internal static class XlsxCalcChainValidator
{
    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string WorkbookPart = "xl/workbook.xml";
    private const string WorkbookRelsPart = "xl/_rels/workbook.xml.rels";
    private const string CalcChainRelType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/calcChain";

    public static void Validate(Stream packageStream)
    {
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);
        var workbookRels = archive.GetEntry(WorkbookRelsPart) is { } relsEntry ? XlsxPackageXmlEditor.LoadXml(relsEntry) : null;
        var calcChainPath = workbookRels?.Root?.Elements(PackageRelNs + "Relationship")
            .Where(relationship => (string?)relationship.Attribute("Type") == CalcChainRelType)
            .Select(relationship => XlsxPackagePath.ResolveRelationshipTarget(WorkbookPart, (string?)relationship.Attribute("Target") ?? ""))
            .FirstOrDefault(path => archive.GetEntry(path) is not null);
        if (calcChainPath is null || archive.GetEntry(WorkbookPart) is not { } workbookEntry)
            return;

        if (!Matches(archive, XlsxPackageXmlEditor.LoadXml(workbookEntry), workbookRels!, XlsxPackageXmlEditor.LoadXml(archive.GetEntry(calcChainPath)!)))
            XlsxExcelCompatibilityNormalizer.RemoveCalcChain(archive);
    }

    // True when every cell the chain names holds a formula, or lies in an array formula's range.
    private static bool Matches(ZipArchive archive, XDocument workbook, XDocument workbookRels, XDocument calcChain)
    {
        var targets = workbookRels.Root!.Elements(PackageRelNs + "Relationship").ToDictionary(
            relationship => (string?)relationship.Attribute("Id") ?? "",
            relationship => XlsxPackagePath.ResolveRelationshipTarget(WorkbookPart, (string?)relationship.Attribute("Target") ?? ""),
            StringComparer.Ordinal);
        var sheetPaths = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var sheet in workbook.Root?.Element(MainNs + "sheets")?.Elements(MainNs + "sheet") ?? [])
        {
            if ((string?)sheet.Attribute("sheetId") is { } id && (string?)sheet.Attribute(RelNs + "id") is { } rid && targets.TryGetValue(rid, out var path))
                sheetPaths[id] = path;
        }

        var sheets = new Dictionary<string, (HashSet<string> Formulas, List<(int Row1, int Col1, int Row2, int Col2)> Arrays)?>(StringComparer.Ordinal);
        string? sheetId = null;
        foreach (var entry in calcChain.Root?.Elements(MainNs + "c") ?? [])
        {
            sheetId = (string?)entry.Attribute("i") ?? sheetId;
            var reference = (string?)entry.Attribute("r");
            if (sheetId is null || reference is null)
                return false;
            if (!sheets.TryGetValue(sheetId, out var formulas))
                sheets[sheetId] = formulas = LoadFormulaCells(archive, sheetPaths.GetValueOrDefault(sheetId));
            if (formulas is not { } known || !TryParse(reference, out var row, out var column))
                return false;
            if (!known.Formulas.Contains(reference.ToUpperInvariant()) &&
                !known.Arrays.Any(range => row >= range.Row1 && row <= range.Row2 && column >= range.Col1 && column <= range.Col2))
                return false;
        }

        return true;
    }

    private static (HashSet<string>, List<(int, int, int, int)>)? LoadFormulaCells(ZipArchive archive, string? path)
    {
        if (path is null || archive.GetEntry(path) is not { } entry)
            return null;
        var formulas = new HashSet<string>(StringComparer.Ordinal);
        var arrays = new List<(int, int, int, int)>();
        foreach (var cell in XlsxPackageXmlEditor.LoadXml(entry).Root?.Element(MainNs + "sheetData")?.Elements(MainNs + "row").Elements(MainNs + "c") ?? [])
        {
            if (cell.Element(MainNs + "f") is not { } formula || (string?)cell.Attribute("r") is not { } reference)
                continue;
            formulas.Add(reference.ToUpperInvariant());
            if ((string?)formula.Attribute("t") == "array" && (string?)formula.Attribute("ref") is { } range)
            {
                var parts = range.Split(':');
                if (TryParse(parts[0], out var row1, out var col1) && TryParse(parts[^1], out var row2, out var col2))
                    arrays.Add((row1, col1, row2, col2));
            }
        }
        return (formulas, arrays);
    }

    private static bool TryParse(string reference, out int row, out int column)
    {
        row = column = 0;
        var i = 0;
        for (; i < reference.Length && char.IsAsciiLetter(reference[i]); i++)
            column = column * 26 + (char.ToUpperInvariant(reference[i]) - 'A' + 1);
        for (; i < reference.Length && char.IsAsciiDigit(reference[i]); i++)
            row = row * 10 + (reference[i] - '0');
        return i == reference.Length && row > 0 && column > 0;
    }
}
