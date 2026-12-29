using System.IO;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Opc;

namespace FreeX.Core.IO;

/// <summary>
/// Repairs frozen panes that name panes they do not make, in sheet views and custom views: a
/// pane frozen on one side only, with its zero split written and the bottom-right pane active, as
/// an older FreeX saved after a delete took every frozen column or row. Excel refuses such a file.
/// This runs once at load against the source-package snapshot bytes, like
/// <see cref="XlsxWorksheetPageSetupDpiSanitizer"/>, so every save path (verbatim source copy,
/// cell patch save and full save) writes the repaired pane.
/// </summary>
internal static class XlsxWorksheetFrozenPaneSanitizer
{
    private static readonly XNamespace WorksheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private const long MaxStreamedWorksheetCharacters = 4L * 1024L * 1024L * 1024L;

    /// <summary>Returns true when a worksheet's pane was repaired (the package bytes were rewritten in place).</summary>
    public static bool Sanitize(MemoryStream packageStream)
    {
        if (!HasInconsistentFrozenPane(packageStream))
            return false;

        try
        {
            return Repair(packageStream);
        }
        finally
        {
            packageStream.Position = 0;
        }
    }

    private static bool Repair(MemoryStream packageStream)
    {

        packageStream.Position = 0;
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);
        var changedAny = false;
        foreach (var entry in archive.Entries.Where(XlsxPackagePath.IsWorksheetXmlEntry).ToList())
        {
            if (!EntryHasInconsistentFrozenPane(entry))
                continue;

            var xml = XlsxPackageXmlEditor.LoadXml(entry);
            if (xml.Root is not { } root)
                continue;

            var changed = false;
            foreach (var view in Views(root))
                changed |= XlsxWorksheetSheetViewNormalizer.RepairFrozenPane(view);
            if (changed)
            {
                XlsxPackageXmlEditor.ReplaceXml(archive, entry.FullName, xml);
                changedAny = true;
            }
        }

        return changedAny;
    }

    private static IEnumerable<XElement> Views(XElement root) =>
        (root.Element(WorksheetNs + "sheetViews")?.Elements(WorksheetNs + "sheetView") ?? [])
        .Concat(root.Element(WorksheetNs + "customSheetViews")?.Elements(WorksheetNs + "customSheetView") ?? [])
        .ToList();

    // Cheap pre-scan: only pay the unzip/parse/rezip cost for the rare files that need it.
    private static bool HasInconsistentFrozenPane(MemoryStream packageStream)
    {
        try
        {
            packageStream.Position = 0;
            using var archive = new ZipArchive(packageStream, ZipArchiveMode.Read, leaveOpen: true);
            return archive.Entries.Where(XlsxPackagePath.IsWorksheetXmlEntry).Any(EntryHasInconsistentFrozenPane);
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException)
        {
            // Not a readable package (or a malformed worksheet): leave it to the load to report.
            return false;
        }
        finally
        {
            packageStream.Position = 0;
        }
    }

    // STREAMING scan of one worksheet part: skips sheetData and every other element without
    // building a DOM, and parses only the (small) sheet views and custom views.
    private static bool EntryHasInconsistentFrozenPane(ZipArchiveEntry entry)
    {
        var settings = SecureXmlReaderSettings.Create(MaxStreamedWorksheetCharacters);
        settings.IgnoreComments = true;
        settings.IgnoreProcessingInstructions = true;
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, settings);
        if (reader.MoveToContent() != XmlNodeType.Element || reader.IsEmptyElement)
            return false;

        var depth = reader.Depth;
        reader.Read();
        while (!reader.EOF && reader.Depth > depth)
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                reader.Read();
                continue;
            }

            if (reader.NamespaceURI == WorksheetNs.NamespaceName &&
                reader.LocalName is "sheetViews" or "customSheetViews")
            {
                var views = XElement.Load(reader.ReadSubtree());
                if (views.Elements().Any(XlsxWorksheetSheetViewNormalizer.HasInconsistentFrozenPane))
                    return true;
                reader.Skip();
                continue;
            }

            reader.Skip();
        }

        return false;
    }
}
