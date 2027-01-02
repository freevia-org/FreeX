using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

// Excel 4.0 macro sheets of an .xlsm or .xlsb: FreeX doesn't load them as sheets, but keeps their
// parts, which .xlsm and .xlsb saves write back (XlsxUnsupportedSheetReferencePreserver). A plain
// .xlsx cannot hold one: Excel refuses such a file, and its own Save As .xlsx leaves them out.
public sealed partial class XlsxFileAdapter
{
    private const string MacroSheetRelationshipSuffix = "/xlMacrosheet";
    private const string IntlMacroSheetRelationshipSuffix = "/xlIntlMacrosheet";

    /// <summary>The macro sheets of the package a workbook was opened from: names and part paths.</summary>
    internal static IReadOnlyList<(string Name, string Part)> GetSourceMacroSheets(Workbook workbook)
    {
        if (!SourcePackages.TryGetValue(workbook, out var sourcePackage))
            return [];
        try
        {
            using var stream = sourcePackage.OpenRead();
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            return ReadMacroSheets(archive);
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException or IOException)
        {
            return [];
        }
    }

    private static IReadOnlyList<(string Name, string Part)> ReadMacroSheets(ZipArchive archive)
    {
        if (archive.GetEntry("xl/workbook.xml") is not { } workbookEntry ||
            archive.GetEntry("xl/_rels/workbook.xml.rels") is not { } relsEntry)
            return [];
        XNamespace workbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace packageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        var macroTargets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rel in XlsxPackageXmlEditor.LoadXml(relsEntry).Root?.Elements(packageRelNs + "Relationship") ?? [])
        {
            var type = rel.Attribute("Type")?.Value ?? "";
            if ((type.EndsWith(MacroSheetRelationshipSuffix, StringComparison.Ordinal) ||
                 type.EndsWith(IntlMacroSheetRelationshipSuffix, StringComparison.Ordinal)) &&
                rel.Attribute("Id")?.Value is { } id && rel.Attribute("Target")?.Value is { } target)
                macroTargets[id] = XlsxPackagePath.ResolveRelationshipTarget("xl/workbook.xml", target);
        }
        if (macroTargets.Count == 0)
            return [];
        return XlsxPackageXmlEditor.LoadXml(workbookEntry).Root?.Element(workbookNs + "sheets")?.Elements(workbookNs + "sheet")
            .Where(sheet => sheet.Attribute(relNs + "id")?.Value is { } id && macroTargets.ContainsKey(id))
            .Select(sheet => (sheet.Attribute("name")?.Value ?? "", macroTargets[sheet.Attribute(relNs + "id")!.Value]))
            .ToList() ?? [];
    }

    // The macro sheets' parts and their relationship parts, left out of a plain .xlsx save.
    private static IEnumerable<string> MacroSheetPackageParts(ZipArchive archive) =>
        ReadMacroSheets(archive).SelectMany(sheet =>
        {
            var slash = sheet.Part.LastIndexOf('/');
            return new[] { sheet.Part, sheet.Part[..(slash + 1)] + "_rels/" + sheet.Part[(slash + 1)..] + ".rels" };
        });

    private static void AddMacroSheetLoadWarning(Workbook workbook, List<string> warnings)
    {
        foreach (var (name, _) in GetSourceMacroSheets(workbook))
            warnings.Add($"[macro-sheet]: Sheet '{name}' is an Excel 4.0 macro sheet. FreeX keeps it but does not show it " +
                "or run its macros. Saving as .xlsm or .xlsb keeps it; saving as .xlsx or in the Excel 97-2003 format leaves it out.");
    }
}
