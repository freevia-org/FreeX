using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Rewrites the relative path of each linked workbook in a saved .xlsx package for the folder the
/// package is saved to (see <see cref="ExternalLinkPathRebase"/>). Only the relationship the
/// <c>externalBook r:id</c> names is changed; Excel's second, full-path relationship already names
/// the file wherever the package goes.
/// </summary>
internal static class XlsxExternalLinkPathRebaser
{
    private static readonly XNamespace[] RelationshipNamespaces =
    [
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships",
        "http://purl.oclc.org/ooxml/officeDocument/relationships",
    ];

    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    public static void Apply(Stream package, Workbook workbook)
    {
        if (workbook.ExternalLinks.Count == 0 || ExternalLinkPathRebase.Folders(workbook) is not { } folders)
            return;

        try
        {
            package.Position = 0;
            using var archive = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true);
            var linkParts = archive.Entries
                .Select(entry => entry.FullName)
                .Where(name => name.StartsWith("xl/externalLinks/", StringComparison.OrdinalIgnoreCase) &&
                               !name.Contains("/_rels/", StringComparison.OrdinalIgnoreCase) &&
                               name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var partPath in linkParts)
            {
                var relsPath = XlsxPackagePath.GetRelationshipPartPath(partPath);
                if (archive.GetEntry(partPath) is not { } partEntry || archive.GetEntry(relsPath) is not { } relsEntry)
                    continue;

                var book = XlsxPackageXmlEditor.LoadXml(partEntry).Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "externalBook");
                var id = RelationshipNamespaces.Select(ns => (string?)book?.Attribute(ns + "id")).FirstOrDefault(value => value is not null);
                if (id is null)
                    continue;

                var rels = XlsxPackageXmlEditor.LoadXml(relsEntry);
                var relationship = rels.Root?.Elements(PackageRelNs + "Relationship")
                    .FirstOrDefault(element => string.Equals((string?)element.Attribute("Id"), id, StringComparison.Ordinal));
                if (relationship?.Attribute("Target")?.Value is not { } target ||
                    ExternalLinkPathRebase.ResolveRelative(target, folders.From) is not { } fullPath)
                {
                    continue;
                }

                var rebased = ExternalLinkPathRebase.XlsxTarget(fullPath, folders.To);
                if (string.Equals(rebased, target, StringComparison.Ordinal))
                    continue;
                relationship.SetAttributeValue("Target", rebased);
                XlsxPackageXmlEditor.ReplaceXml(archive, relsPath, rels);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException)
        {
            // A package FreeX just wrote is readable; should a part not be, its links stay as written.
        }
        finally
        {
            package.Position = 0;
        }
    }
}
