using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace FreeX.Core.IO;

/// <summary>
/// Makes numeric cells in Excel's serial 60 band safe for ClosedXML's DateTime-backed load path.
/// This only changes a transient parser copy; the source package and FreeX model values retain
/// their original serials.
/// </summary>
internal static class XlsxSerial60BandLoadSanitizer
{
    private const string WorksheetPathPrefix = "xl/worksheets/";
    private static readonly XNamespace SpreadsheetNs =
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static MemoryStream CreateParserCopy(MemoryStream sourcePackage)
    {
        sourcePackage.Position = 0;
        var sanitized = new MemoryStream();
        try
        {
            sourcePackage.CopyTo(sanitized);
            using (var archive = new ZipArchive(sanitized, ZipArchiveMode.Update, leaveOpen: true))
            {
                foreach (var entry in archive.Entries.Where(entry =>
                             entry.FullName.StartsWith(WorksheetPathPrefix, StringComparison.OrdinalIgnoreCase) &&
                             entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToArray())
                {
                    var worksheet = XlsxPackageXmlEditor.LoadXml(entry);
                    var changed = false;
                    foreach (var cell in worksheet.Descendants(SpreadsheetNs + "c"))
                    {
                        var type = cell.Attribute("t")?.Value;
                        if (type is not null and not "n")
                            continue;

                        // Only cells the layout reader recorded (by their r reference) get their
                        // serial restored after parsing; shifting any other cell would lose a day.
                        if (string.IsNullOrWhiteSpace(cell.Attribute("r")?.Value))
                            continue;

                        var value = cell.Element(SpreadsheetNs + "v");
                        if (!double.TryParse(
                                value?.Value,
                                NumberStyles.Float,
                                CultureInfo.InvariantCulture,
                                out var serial) ||
                            !double.IsFinite(serial) ||
                            serial is < 60 or >= 61)
                        {
                            continue;
                        }

                        // 59.x is a real Gregorian date that ClosedXML can load. FreeX captured the
                        // original value from the unmodified worksheet layout before this parser copy
                        // was made, and restores it after ClosedXML materializes the cell.
                        value!.Value = (serial - 1).ToString("R", CultureInfo.InvariantCulture);
                        changed = true;
                    }

                    if (changed)
                        XlsxPackageXmlEditor.ReplaceXml(archive, entry.FullName, worksheet);
                }
            }

            sanitized.Position = 0;
            return sanitized;
        }
        catch
        {
            sanitized.Dispose();
            throw;
        }
        finally
        {
            sourcePackage.Position = 0;
        }
    }
}
