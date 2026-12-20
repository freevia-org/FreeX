using System.Globalization;
using System.IO.Compression;
using System.Xml;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static class XlsxRowColumnGradientStyleReader
{
    internal sealed class Styles
    {
        public Dictionary<uint, int> Rows { get; } = [];
        public Dictionary<uint, int> Columns { get; } = [];
    }

    public static Dictionary<string, Styles> Read(Stream package, XlsxCellGradientFillTable gradients)
    {
        var result = new Dictionary<string, Styles>(StringComparer.OrdinalIgnoreCase);
        if (!gradients.HasAny)
            return result;

        package.Position = 0;
        using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        if (XlsxWorkbookWorksheetPathMap.TryCreate(archive) is not { } paths)
            return result;
        foreach (var sheet in paths.Worksheets)
        {
            if (archive.GetEntry(sheet.WorksheetPath) is not { } entry)
                continue;
            using var stream = entry.Open();
            using var reader = XmlReader.Create(stream, SecureXmlReaderSettings.Create());
            var styles = new Styles();
            reader.Read();
            while (!reader.EOF)
            {
                if (reader.NodeType == XmlNodeType.Element &&
                    reader.NamespaceURI == "http://schemas.openxmlformats.org/spreadsheetml/2006/main")
                {
                    if (reader.LocalName == "col" && TryIndex(reader.GetAttribute("style"), out var colStyle) &&
                        gradients.TryGet(colStyle, out _) && TryUInt(reader.GetAttribute("min"), out var min) &&
                        TryUInt(reader.GetAttribute("max"), out var max))
                    {
                        for (var col = Math.Max(1u, min); col <= Math.Min(max, CellAddress.MaxCol); col++)
                            styles.Columns[col] = colStyle;
                    }
                    else if (reader.LocalName == "row")
                    {
                        if (XlsxWorksheetXmlValueParser.IsTruthy(reader.GetAttribute("customFormat")) &&
                            TryUInt(reader.GetAttribute("r"), out var row) && row is > 0 and <= CellAddress.MaxRow &&
                            TryIndex(reader.GetAttribute("s"), out var rowStyle) && gradients.TryGet(rowStyle, out _))
                            styles.Rows[row] = rowStyle;
                        // Cell-level styles are handled by the normal cell reader.
                        reader.Skip();
                        continue;
                    }
                }
                reader.Read();
            }
            if (styles.Rows.Count > 0 || styles.Columns.Count > 0)
                result[sheet.SheetName] = styles;
        }
        return result;
    }

    private static bool TryIndex(string? text, out int index) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out index) && index >= 0;

    private static bool TryUInt(string? text, out uint value) =>
        uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
