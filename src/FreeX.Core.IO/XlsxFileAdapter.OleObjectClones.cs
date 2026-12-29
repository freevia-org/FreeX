using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

public sealed partial class XlsxFileAdapter
{
    private static readonly ConditionalWeakTable<Workbook, Dictionary<OleObjectModel, string>> OleSourceLocations = new();
    private static readonly XNamespace OleSheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    // Keep only paths and object identities at load time. Payloads, VML and drawing
    // resources are captured from the preserved package only when a clone is saved.
    // The saved package is now what objects loaded from the file are kept from on the next save.
    // An object a command removed before this save is not in it, so undo must not count on it.
    private static void AdvanceSourcePackageVersions(Workbook workbook)
    {
        foreach (var sheet in workbook.Sheets)
            sheet.AdvanceSourcePackageVersion();
    }

    private static void RememberOleSourceLocations(Workbook workbook, Stream package)
    {
        OleSourceLocations.Remove(workbook);
        if (!workbook.Sheets.Any(sheet => sheet.OleObjects.Any(item => item.IsSourceLoaded)))
            return;

        var position = package.Position;
        try
        {
            package.Position = 0;
            using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
            var paths = XlsxWorkbookWorksheetPathMap.TryCreate(archive);
            if (paths is null)
                return;
            var locations = new Dictionary<OleObjectModel, string>(ReferenceEqualityComparer.Instance);
            foreach (var sheet in workbook.Sheets)
            {
                if (!paths.SheetPathsByName.TryGetValue(sheet.Name, out var path))
                    continue;
                foreach (var item in sheet.OleObjects.Where(item => item.IsSourceLoaded && item.ShapeId.HasValue))
                    locations[item] = path;
            }
            OleSourceLocations.Add(workbook, locations);
        }
        finally
        {
            package.Position = position;
        }
    }

    private static void PrepareOleObjectClones(Workbook workbook)
    {
        var clones = workbook.Sheets.SelectMany(sheet => sheet.OleObjects)
            .Where(item => !item.IsSourceLoaded && item.SourceObjectForClone is not null).ToArray();
        if (clones.Length == 0)
            return;

        OleSourceLocations.TryGetValue(workbook, out var locations);
        SourcePackages.TryGetValue(workbook, out var sourcePackage);
        using var source = sourcePackage?.OpenRead();
        using var archive = source is null ? null : new ZipArchive(source, ZipArchiveMode.Read);
        var captured = new Dictionary<OleObjectModel, OleObjectSourceCapsule>(ReferenceEqualityComparer.Instance);
        foreach (var clone in clones)
        {
            var original = clone.SourceObjectForClone!;
            if (!captured.TryGetValue(original, out var capsule))
            {
                if (archive is not null && locations is not null && locations.TryGetValue(original, out var path) &&
                    original.ShapeId is { } shapeId && archive.GetEntry(path) is { } entry)
                {
                    var worksheet = XlsxPackageXmlEditor.LoadXml(entry);
                    var container = worksheet.Root?.Element(OleSheetNs + "oleObjects");
                    var matches = container is null ? [] : XlsxFormControlMapper
                        .EnumerateDescendantsThroughAlternateContent(container, OleSheetNs + "oleObject")
                        .Where(element => (string?)element.Attribute("shapeId") == shapeId.ToString(CultureInfo.InvariantCulture))
                        .ToArray();
                    if (matches.Length != 1)
                        throw new InvalidDataException("The source OLE object for the duplicated sheet is missing or ambiguous.");
                    capsule = XlsxOleObjectSourceCapsule.Capture(archive, path, matches[0], original);
                }
                else if (original.SourceCapsule is { } retained)
                {
                    capsule = retained;
                }
                else
                {
                    throw new InvalidDataException("The source OLE package for the duplicated sheet is no longer available.");
                }
                captured.Add(original, capsule);
            }
            clone.SourceCapsule = capsule;
            clone.SourceXlsxPrintObject = original.SourceXlsxPrintObject;
        }
    }

}
