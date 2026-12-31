using System.IO;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace FreeX.Core.IO;

/// <summary>
/// Repairs a linked workbook whose <c>externalBook r:id</c> names a relationship that its part does
/// not have. Excel 2021 and later give a linked workbook two <c>externalLinkPath</c> relationships to
/// the same file (one for <c>externalBook r:id</c>, one for <c>xxl21:alternateUrls/absoluteUrl</c>);
/// FreeX 0.9.1 dropped one of them on save, and Excel refuses the resulting file. The missing
/// relationship is recreated, with its original Id, only when the part's own relationships leave no
/// doubt about the file it pointed to: every <c>externalLinkPath</c> relationship of that part has
/// the same target. Each link part is judged on its own relationships, never another part's. A part
/// whose r:id already resolves is never touched. This runs once at load against the source-package
/// bytes, like <see cref="XlsxWorksheetFrozenPaneSanitizer"/>, so every save path writes the repair.
/// </summary>
internal static class XlsxExternalLinkRelationshipRepairer
{
    private static readonly XNamespace WorkbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace StrictWorkbookNs = "http://purl.oclc.org/ooxml/spreadsheetml/main";
    private static readonly XNamespace RelationshipNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace StrictRelationshipNs = "http://purl.oclc.org/ooxml/officeDocument/relationships";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    private const string ExternalLinksDirectory = "xl/externalLinks/";

    /// <summary>
    /// Returns true when a part was repaired (the package bytes were rewritten in place). Adds a
    /// warning for each link whose missing relationship could not be recreated unambiguously.
    /// </summary>
    public static bool Repair(MemoryStream packageStream, List<string> warnings)
    {
        try
        {
            var plans = Plan(packageStream, warnings);
            if (plans.Count == 0)
                return false;

            packageStream.Position = 0;
            using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);
            foreach (var plan in plans)
            {
                var relsEntry = archive.GetEntry(plan.RelsPath);
                if (relsEntry is null)
                    continue;
                var rels = XlsxPackageXmlEditor.LoadXml(relsEntry);
                var copy = new XElement(plan.Template);
                copy.SetAttributeValue("Id", plan.MissingId);
                rels.Root!.Add(copy);
                XlsxPackageXmlEditor.ReplaceXml(archive, plan.RelsPath, rels);
            }

            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException)
        {
            // Not a readable package (or a malformed part): leave it to the load to report.
            return false;
        }
        finally
        {
            packageStream.Position = 0;
        }
    }

    private sealed record RepairPlan(string RelsPath, string MissingId, XElement Template);

    private static List<RepairPlan> Plan(MemoryStream packageStream, List<string> warnings)
    {
        var plans = new List<RepairPlan>();
        packageStream.Position = 0;
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Read, leaveOpen: true);
        foreach (var entry in archive.Entries.Where(IsExternalLinkPart).ToList())
        {
            var root = XlsxPackageXmlEditor.LoadXml(entry).Root;
            var book = root?.Element(WorkbookNs + "externalBook") ?? root?.Element(StrictWorkbookNs + "externalBook");
            // Whitespace around the id is padding the schema normalizer trims later, not a different id.
            var id = ((string?)book?.Attribute(RelationshipNs + "id") ?? (string?)book?.Attribute(StrictRelationshipNs + "id"))?.Trim();
            if (string.IsNullOrEmpty(id))
                continue;

            var relsPath = RelsPathFor(entry.FullName);
            var relationships = archive.GetEntry(relsPath) is { } relsEntry
                ? XlsxPackageXmlEditor.LoadXml(relsEntry).Root?.Elements(PackageRelNs + "Relationship").ToList() ?? []
                : [];
            if (relationships.Any(r => ((string?)r.Attribute("Id"))?.Trim() == id))
                continue;

            var linkPaths = relationships.Where(IsExternalLinkPath).ToList();
            var targets = linkPaths
                .Select(r => ((string?)r.Attribute("Target") ?? "", (string?)r.Attribute("TargetMode") ?? ""))
                .Distinct()
                .Count();
            if (targets == 1)
            {
                plans.Add(new RepairPlan(relsPath, id, linkPaths[0]));
                continue;
            }

            warnings.Add(
                $"The link to another workbook in {entry.FullName} has lost the path to that workbook, and " +
                "FreeX could not tell which file it pointed to. Excel may refuse to open this file after saving; " +
                "use a copy saved before the link was damaged.");
        }

        return plans;
    }

    private static bool IsExternalLinkPart(ZipArchiveEntry entry) =>
        entry.FullName.StartsWith(ExternalLinksDirectory, StringComparison.OrdinalIgnoreCase) &&
        entry.FullName.IndexOf('/', ExternalLinksDirectory.Length) < 0 &&
        entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);

    private static bool IsExternalLinkPath(XElement relationship) =>
        ((string?)relationship.Attribute("Type") ?? "").EndsWith("/externalLinkPath", StringComparison.Ordinal);

    private static string RelsPathFor(string partPath) =>
        ExternalLinksDirectory + "_rels/" + partPath[ExternalLinksDirectory.Length..] + ".rels";
}
