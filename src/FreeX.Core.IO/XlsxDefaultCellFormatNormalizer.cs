using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace FreeX.Core.IO;

/// <summary>
/// ClosedXML always writes its own default format (Calibri 11, black) as font 0 and cell format 0,
/// and gives each sheet the workbook's real default format through a whole-sheet column carrier
/// (<c>&lt;col min="1" max="16384" width="9.140625" style="n" customWidth="1"/&gt;</c>). Excel takes
/// its Normal style and default column width from those, so every saved workbook showed Normal as
/// Calibri (a sheet added in Excel came up in Calibri) and every default-width column got
/// ClosedXML's fixed width, which on a scaled display is wider than Excel's own default and moves
/// charts, slicers and shapes anchored to the columns.
///
/// When no cell uses format 0 itself, format 0 becomes the carrier's format, font 0 becomes its
/// font, and the carrier columns are dropped, which is how Excel writes such a workbook.
/// </summary>
internal static class XlsxDefaultCellFormatNormalizer
{
    private const string StylesPartPath = "xl/styles.xml";
    private const string ClosedXmlCarrierWidth = "9.140625";
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static void Normalize(Stream packageStream)
    {
        packageStream.Position = 0;
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);
        if (archive.GetEntry(StylesPartPath) is not { } stylesEntry)
            return;

        var worksheets = archive.Entries
            .Where(XlsxPackagePath.IsWorksheetXmlEntry)
            .Select(entry => (Path: entry.FullName, Xml: XlsxPackageXmlEditor.LoadXml(entry)))
            .Where(sheet => sheet.Xml.Root is not null)
            .ToList();

        foreach (var (path, xml) in worksheets)
        {
            if (RemoveColumnFormatEchoCells(xml.Root!))
                XlsxPackageXmlEditor.ReplaceXml(archive, path, xml);
        }

        string? carrierStyle = null;
        foreach (var (_, xml) in worksheets)
        {
            var carrierColumns = CarrierColumns(xml.Root!);
            foreach (var style in carrierColumns.Select(col => (string?)col.Attribute("style")).Distinct())
            {
                if (carrierStyle is not null && carrierStyle != style)
                    return; // Sheets with different defaults: leave them as written.
                carrierStyle = style;
            }

            if (UsesFormatZero(xml.Root!))
                return;
        }

        if (carrierStyle is null ||
            !int.TryParse(carrierStyle, NumberStyles.None, CultureInfo.InvariantCulture, out var carrierIndex) ||
            carrierIndex == 0)
        {
            return;
        }

        var styles = XlsxPackageXmlEditor.LoadXml(stylesEntry);
        var cellXfs = styles.Root?.Element(Ns + "cellXfs")?.Elements(Ns + "xf").ToList();
        var fonts = styles.Root?.Element(Ns + "fonts")?.Elements(Ns + "font").ToList();
        if (cellXfs is null || fonts is null || carrierIndex >= cellXfs.Count)
            return;

        // Format 0 takes the carrier's formatting (it is unused, so nothing else changes).
        var defaultXf = new XElement(cellXfs[carrierIndex]);
        defaultXf.SetAttributeValue("xfId", "0");
        cellXfs[0].ReplaceWith(defaultXf);

        // Font 0 becomes the default font; every reference to the two fonts is swapped.
        if (int.TryParse((string?)defaultXf.Attribute("fontId"), NumberStyles.None, CultureInfo.InvariantCulture, out var defaultFont) &&
            defaultFont > 0 && defaultFont < fonts.Count)
        {
            var first = new XElement(fonts[0]);
            fonts[0].ReplaceWith(new XElement(fonts[defaultFont]));
            fonts[defaultFont].ReplaceWith(first);
            var zero = "0";
            var other = defaultFont.ToString(CultureInfo.InvariantCulture);
            foreach (var xf in styles.Root!.Descendants(Ns + "xf"))
            {
                var fontId = (string?)xf.Attribute("fontId");
                if (fontId == zero)
                    xf.SetAttributeValue("fontId", other);
                else if (fontId == other)
                    xf.SetAttributeValue("fontId", zero);
            }
        }

        // Excel's Normal style takes its font from its cell style format; point it at the default font.
        var normal = styles.Root!.Element(Ns + "cellStyles")?.Elements(Ns + "cellStyle")
            .FirstOrDefault(style => (string?)style.Attribute("builtinId") == "0" || (string?)style.Attribute("name") == "Normal");
        if (normal is not null &&
            int.TryParse((string?)normal.Attribute("xfId"), NumberStyles.None, CultureInfo.InvariantCulture, out var normalXfId) &&
            styles.Root.Element(Ns + "cellStyleXfs")?.Elements(Ns + "xf").ElementAtOrDefault(normalXfId) is { } normalXf)
        {
            normalXf.SetAttributeValue("fontId", defaultXf.Attribute("fontId")?.Value);
        }

        XlsxPackageXmlEditor.ReplaceXml(archive, StylesPartPath, styles);

        foreach (var (path, xml) in worksheets)
        {
            var root = xml.Root!;

            // Format 0 is now the carrier's format, so what uses the carrier uses format 0, as
            // Excel writes it: a cell without s, a formatted row or column with s="0". A plain
            // cell in a formatted row or column (no s in Excel) is one of these.
            var rewritten = false;
            foreach (var row in root.Element(Ns + "sheetData")?.Elements(Ns + "row") ?? [])
            {
                if ((string?)row.Attribute("s") == carrierStyle)
                {
                    row.SetAttributeValue("s", "0");
                    rewritten = true;
                }

                foreach (var cell in row.Elements(Ns + "c").Where(cell => (string?)cell.Attribute("s") == carrierStyle))
                {
                    cell.Attribute("s")!.Remove();
                    rewritten = true;
                }
            }

            var cols = root.Element(Ns + "cols");
            if (cols is null)
            {
                if (rewritten)
                    XlsxPackageXmlEditor.ReplaceXml(archive, path, xml);
                continue;
            }

            var removed = false;
            var carrier = CarrierColumns(root);
            foreach (var col in cols.Elements(Ns + "col").ToList())
            {
                if ((string?)col.Attribute("style") != carrierStyle)
                    continue;

                // A plain piece of the carrier goes; one with a width, hidden or in an outline (a
                // whole sheet of columns made wider, say) keeps that, with format 0, as Excel writes it.
                if (carrier.Contains(col) && IsCarrierPiece(col) || IsDefaultWidthColumn(col))
                    col.Remove();
                else
                    col.Attribute("style")!.Remove();
                removed = true;
            }

            if (!removed && !rewritten)
                continue;
            if (!cols.HasElements)
                cols.Remove();
            XlsxPackageXmlEditor.ReplaceXml(archive, path, xml);
        }
    }

    // ClosedXML writes an empty cell where a row it sized or hid crosses a formatted column (an
    // empty <c r="XFD3" s="2"/> in a hidden row 3 under a bold column XFD). Excel writes no cell
    // there: the column's format already shows. An empty cell with its column's format, in a row
    // with no format of its own, is dropped.
    private static bool RemoveColumnFormatEchoCells(XElement root)
    {
        if (root.Element(Ns + "sheetData") is not { } sheetData)
            return false;

        var columns = Columns(root)
            .Select(col => (Min: ParseColumn(col.Attribute("min")), Max: ParseColumn(col.Attribute("max")), Style: (string?)col.Attribute("style") ?? "0"))
            .ToList();
        if (columns.Count == 0)
            return false;

        var removed = false;
        foreach (var row in sheetData.Elements(Ns + "row"))
        {
            if (IsTrue(row.Attribute("customFormat")))
                continue;

            foreach (var cell in row.Elements(Ns + "c").ToList())
            {
                if (cell.HasElements || cell.Attributes().Any(attribute => attribute.Name.LocalName is not ("r" or "s")) ||
                    ColumnIndex((string?)cell.Attribute("r")) is not { } column)
                {
                    continue;
                }

                var columnStyle = columns.FirstOrDefault(col => col.Min <= column && column <= col.Max).Style ?? "0";
                if (((string?)cell.Attribute("s") ?? "0") != columnStyle)
                    continue;

                cell.Remove();
                removed = true;
            }
        }

        return removed;
    }

    private static long? ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference))
            return null;

        long column = 0;
        foreach (var character in reference)
        {
            if (character is >= 'A' and <= 'Z')
                column = column * 26 + (character - 'A' + 1);
            else
                break;
        }

        return column > 0 ? column : null;
    }

    private static IEnumerable<XElement> Columns(XElement root) =>
        root.Element(Ns + "cols")?.Elements(Ns + "col") ?? [];

    // ClosedXML's carrier: one format on columns that, with the columns that have a format of
    // their own (ClosedXML splits it around those), cover the whole sheet up to its last column.
    // The column width writer may already have split it per column, and those columns may have a
    // width of their own: all of them carry the default format.
    private static List<XElement> CarrierColumns(XElement root)
    {
        var styled = Columns(root).Where(col => col.Attribute("style") is not null).ToList();
        var next = 1L;
        foreach (var (min, max) in styled
                     .Select(col => (Min: ParseColumn(col.Attribute("min")), Max: ParseColumn(col.Attribute("max"))))
                     .OrderBy(range => range.Min))
        {
            if (min != next || max < min)
                return [];
            next = max + 1;
        }

        if (next != 16385)
            return [];

        // The carrier is the format on most of the sheet's columns: a formatted column can be the
        // last one (XFD), so the carrier need not reach it.
        var carrier = styled.GroupBy(col => (string?)col.Attribute("style"))
            .MaxBy(group => group.Sum(col => ParseColumn(col.Attribute("max")) - ParseColumn(col.Attribute("min")) + 1));
        return carrier?.ToList() ?? [];
    }

    // A piece of the carrier with nothing of its own: no width (or ClosedXML's fixed one), not
    // hidden, not in an outline.
    private static bool IsCarrierPiece(XElement col) =>
        IsPlain(col) && (!IsTrue(col.Attribute("customWidth")) || (string?)col.Attribute("width") == ClosedXmlCarrierWidth);

    private static long ParseColumn(XAttribute? attribute) =>
        long.TryParse(attribute?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : -1;

    private static bool IsPlain(XElement col) =>
        !IsTrue(col.Attribute("hidden")) && !IsTrue(col.Attribute("collapsed")) &&
        (col.Attribute("outlineLevel") is not { } level || level.Value == "0") &&
        !IsTrue(col.Attribute("bestFit")) && !IsTrue(col.Attribute("phonetic"));

    // A column that only carries the default format: no width of its own, not hidden, not in an
    // outline (the per-column pieces the column width writer leaves of the carrier).
    private static bool IsDefaultWidthColumn(XElement col) =>
        IsPlain(col) && !IsTrue(col.Attribute("customWidth"));

    // A cell or a formatted row that uses format 0 (no s, or s="0").
    private static bool UsesFormatZero(XElement root)
    {
        var sheetData = root.Element(Ns + "sheetData");
        if (sheetData is null)
            return false;

        foreach (var row in sheetData.Elements(Ns + "row"))
        {
            if (IsTrue(row.Attribute("customFormat")) && ((string?)row.Attribute("s") ?? "0") == "0")
                return true;
            foreach (var cell in row.Elements(Ns + "c"))
            {
                if (((string?)cell.Attribute("s") ?? "0") == "0")
                    return true;
            }
        }

        return Columns(root).Any(col => (string?)col.Attribute("style") == "0");
    }

    private static bool IsTrue(XAttribute? attribute) =>
        attribute?.Value is "1" or "true";
}
