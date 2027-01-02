using System.IO.Compression;
using FreeX.Core.Model;
using NPOI.POIFS.FileSystem;
using NPOI.POIFS.Macros;

namespace FreeX.Core.IO;

/// <summary>
/// Names the sheets copied in FreeX whose source sheet has macro code. Excel copies a sheet's
/// code module with the sheet; FreeX carries the VBA project through unchanged and cannot add a
/// module to it, so the copy's code would otherwise be missing without a word.
/// </summary>
internal static class CopiedSheetMacroWarnings
{
    private const string VbaProjectPartName = "xl/vbaProject.bin";

    public static IReadOnlyList<string> Build(Workbook workbook, ZipArchive package)
    {
        var copies = workbook.Sheets
            .Where(sheet => !string.IsNullOrWhiteSpace(sheet.CopiedFromCodeName) && !string.IsNullOrWhiteSpace(sheet.CodeName))
            .ToList();
        if (copies.Count == 0 || package.GetEntry(VbaProjectPartName) is not { } entry)
            return [];

        Dictionary<string, string> modules;
        try
        {
            using var buffer = new MemoryStream();
            using (var stream = entry.Open())
                stream.CopyTo(buffer);
            buffer.Position = 0;
            var reader = new VBAMacroReader(new POIFSFileSystem(buffer));
            modules = new Dictionary<string, string>(reader.ReadMacros(), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A project that cannot be read is carried through as it is; nothing is known of its code.
            return [];
        }

        var warnings = new List<string>();
        foreach (var copy in copies)
        {
            if (modules.ContainsKey(copy.CodeName!) ||
                !modules.TryGetValue(copy.CopiedFromCodeName!, out var code) || !HasCode(code))
            {
                continue;
            }

            var sourceName = workbook.Sheets.FirstOrDefault(sheet =>
                string.Equals(sheet.CodeName, copy.CopiedFromCodeName, StringComparison.OrdinalIgnoreCase))?.Name
                ?? copy.CopiedFromCodeName;
            warnings.Add($"[{copy.Name}]: The macro code of {sourceName}, which this sheet was copied from, " +
                         "was not copied along, as FreeX cannot change macro code. Copy the sheet in Excel to take its code along.");
        }

        return warnings;
    }

    // Excel puts "Option Explicit" and Attribute lines into an empty module; neither is code.
    private static bool HasCode(string source) =>
        source.Split('\n')
            .Select(line => line.Trim())
            .Any(line => line.Length > 0 &&
                         !line.StartsWith("Attribute ", StringComparison.OrdinalIgnoreCase) &&
                         !line.StartsWith("Option ", StringComparison.OrdinalIgnoreCase) &&
                         !line.StartsWith('\''));
}
