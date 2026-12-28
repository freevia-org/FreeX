using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// ClosedXML writes a sheet's print titles as relative references (Data!A:A,Data!1:1). Excel writes
/// and expects absolute ones (Data!$A:$A,Data!$1:$1); a relative print-title name is shown that
/// way in Name Manager and moves when used from another cell. Rewrites the _xlnm.Print_Titles
/// names to the absolute form.
/// </summary>
internal static partial class XlsxPrintTitlesAbsoluteWriter
{
    private static readonly XNamespace WorkbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static bool HasPrintTitles(Workbook workbook) =>
        workbook.Sheets.Any(sheet => sheet.PrintTitleRows is not null || sheet.PrintTitleColumns is not null);

    public static void Save(Stream packageStream)
    {
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);
        var entry = archive.GetEntry("xl/workbook.xml");
        if (entry is null)
            return;

        var xml = XlsxPackageXmlEditor.LoadXml(entry);
        var changed = false;
        foreach (var name in xml.Descendants(WorkbookNs + "definedName"))
        {
            if (!string.Equals(name.Attribute("name")?.Value, "_xlnm.Print_Titles", StringComparison.OrdinalIgnoreCase))
                continue;

            var absolute = MakeAbsolute(name.Value);
            if (absolute == name.Value)
                continue;
            name.Value = absolute;
            changed = true;
        }

        if (changed)
            XlsxPackageXmlEditor.ReplaceXml(archive, "xl/workbook.xml", xml);
    }

    internal static string MakeAbsolute(string text) =>
        WholeLineReference().Replace(text, match =>
            match.Groups["sheet"].Value + "$" + match.Groups["a"].Value + ":$" + match.Groups["b"].Value);

    // A whole-row (1:1) or whole-column (A:B) reference after "Sheet!" or "'Sheet name'!".
    [GeneratedRegex(@"(?<sheet>(?:'(?:[^']|'')+'|[^,!'\s]+)!)\$?(?<a>[A-Za-z]{1,3}|\d{1,7}):\$?(?<b>[A-Za-z]{1,3}|\d{1,7})(?![\w$])")]
    private static partial Regex WholeLineReference();
}
