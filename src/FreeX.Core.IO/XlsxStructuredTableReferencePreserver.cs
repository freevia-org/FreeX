using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static class XlsxStructuredTableReferencePreserver
{
    private const string TableRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table";

    public static void Preserve(ZipArchive sourceArchive, ZipArchive targetArchive)
    {
        var context = XlsxSourcePackagePreservationContext.TryCreate(sourceArchive, targetArchive);
        Preserve(context);
    }

    public static void Preserve(XlsxSourcePackagePreservationContext? context, IReadOnlySet<string>? removedTablePartPaths = null)
    {
        if (context is null)
            return;

        var sourceArchive = context.SourceArchive;
        var targetArchive = context.TargetArchive;
        var tableWorksheetPaths = GetWorksheetPathsWithTableRelationships(sourceArchive, context);
        if (tableWorksheetPaths.Count == 0)
            return;

        foreach (var (sheetName, sourceWorksheetPath) in context.SourceSheets)
        {
            if (!tableWorksheetPaths.Contains(sourceWorksheetPath))
                continue;

            // R105: rename-tolerant lookup removed as inert (proven dead this round) --
            // XlsxStructuredTableWriter.Save unconditionally regenerates <tableParts> and the table
            // relationship from the model on every save, for every table FreeX can model.
            if (!context.TargetSheets.TryGetValue(sheetName, out var targetWorksheetPath))
                continue;

            var targetWorksheetEntry = targetArchive.GetEntry(targetWorksheetPath);
            var sourceWorksheetXml = context.GetSourceWorksheetXml(sourceWorksheetPath);
            if (sourceWorksheetXml is null || targetWorksheetEntry is null)
                continue;

            var sourceTableParts = sourceWorksheetXml.Root?
                .Element(context.WorkbookNs + "tableParts")?
                .Elements(context.WorkbookNs + "tablePart")
                .ToList() ?? [];
            if (sourceTableParts.Count == 0)
                continue;

            var sourceWorksheetRels = context.GetSourceRelationshipTargets(sourceWorksheetPath);
            var (targetWorksheetRelsPath, targetWorksheetRelsXml) =
                context.LoadOrCreateTargetRelationships(targetWorksheetPath);

            var preservedTableParts = new List<XElement>();
            foreach (var sourceTablePart in sourceTableParts)
            {
                var sourceRelId = sourceTablePart.Attribute(context.RelNs + "id")?.Value;
                if (string.IsNullOrWhiteSpace(sourceRelId) ||
                    !sourceWorksheetRels.TryGetValue(sourceRelId, out var tablePath) ||
                    removedTablePartPaths?.Contains(XlsxPackagePath.NormalizePackagePath(tablePath)) == true)
                {
                    continue;
                }

                var targetRelId = XlsxPackageXmlEditor.EnsureRelationshipForPackagePart(
                    targetWorksheetRelsXml,
                    context.PackageRelNs,
                    targetWorksheetPath,
                    tablePath,
                    TableRelationshipType);
                preservedTableParts.Add(new XElement(context.WorkbookNs + "tablePart", new XAttribute(context.RelNs + "id", targetRelId)));
            }

            if (preservedTableParts.Count == 0)
                continue;

            context.ReplaceTargetPartXml(targetWorksheetRelsPath, targetWorksheetRelsXml);

            var targetWorksheetXml = XlsxPackageXmlEditor.LoadXml(targetWorksheetEntry);
            var targetRoot = targetWorksheetXml.Root;
            if (targetRoot is null)
                continue;

            targetRoot.Elements(context.WorkbookNs + "tableParts").Remove();
            InsertWorksheetTablePartsInOrder(targetRoot, context.WorkbookNs, new XElement(
                context.WorkbookNs + "tableParts",
                new XAttribute("count", preservedTableParts.Count.ToString(CultureInfo.InvariantCulture)),
                preservedTableParts));
            context.ReplaceTargetPartXml(targetWorksheetPath, targetWorksheetXml);
        }
    }

    private static void InsertWorksheetTablePartsInOrder(
        XElement worksheetRoot,
        XNamespace workbookNs,
        XElement tableParts)
    {
        XElement? extLst = null;
        foreach (var element in worksheetRoot.Elements(workbookNs + "extLst"))
        {
            extLst = element;
            break;
        }

        if (extLst is null)
            worksheetRoot.Add(tableParts);
        else
            extLst.AddBeforeSelf(tableParts);
    }

    /// <summary>
    /// Source table parts of tables FreeX loaded and that are gone from the workbook now (Convert to
    /// Range): they must be neither re-attached to their sheet nor copied as unknown parts, or the
    /// table comes back on reopening. A source table FreeX could not load (its ref does not parse, so
    /// the load dropped it with a warning) is not in the workbook either, and is still preserved.
    /// </summary>
    public static IReadOnlySet<string> GetRemovedTablePartPaths(
        ZipArchive sourceArchive,
        XlsxSourcePackagePreservationContext? context,
        Workbook workbook)
    {
        var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (context is null)
            return removed;

        var currentTableParts = workbook.Sheets
            .SelectMany(sheet => sheet.StructuredTables)
            .Where(table => !string.IsNullOrWhiteSpace(table.PackagePart))
            .Select(table => XlsxPackagePath.NormalizePackagePath(table.PackagePart))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var sourceWorksheetPath in GetWorksheetPathsWithTableRelationships(sourceArchive, context))
        {
            var relationshipTargets = context.GetSourceRelationshipTargets(sourceWorksheetPath);
            var tablePartIds = context.GetSourceWorksheetXml(sourceWorksheetPath)?.Root?
                .Element(context.WorkbookNs + "tableParts")?
                .Elements(context.WorkbookNs + "tablePart")
                .Select(part => part.Attribute(context.RelNs + "id")?.Value)
                .OfType<string>() ?? [];
            foreach (var id in tablePartIds)
            {
                if (!relationshipTargets.TryGetValue(id, out var target))
                    continue;

                var tablePath = XlsxPackagePath.NormalizePackagePath(target);
                if (currentTableParts.Contains(tablePath) ||
                    sourceArchive.GetEntry(tablePath) is not { } tableEntry ||
                    XlsxPackageXmlEditor.LoadXml(tableEntry).Root is not { } tableRoot ||
                    tableRoot.Name.LocalName != "table" ||
                    !LoadsAsATable(tableRoot.Attribute("ref")?.Value))
                {
                    continue;
                }

                removed.Add(tablePath);
                removed.Add(XlsxPackagePath.GetRelationshipPartPath(tablePath));
            }
        }

        return removed;
    }

    private static bool LoadsAsATable(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
            return false;
        try
        {
            GridRange.Parse(reference, new SheetId(Guid.Empty));
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static HashSet<string> GetWorksheetPathsWithTableRelationships(
        ZipArchive sourceArchive,
        XlsxSourcePackagePreservationContext context)
    {
        var worksheetPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sourceWorksheetPath in context.SourceSheets.Values)
        {
            var relationshipsEntry = sourceArchive.GetEntry(XlsxPackagePath.GetRelationshipPartPath(sourceWorksheetPath));
            if (relationshipsEntry is null)
                continue;

            using var relationshipsStream = relationshipsEntry.Open();
            using var reader = new StreamReader(relationshipsStream);
            if (reader.ReadToEnd().Contains(TableRelationshipType, StringComparison.OrdinalIgnoreCase))
                worksheetPaths.Add(sourceWorksheetPath);
        }

        return worksheetPaths;
    }
}
