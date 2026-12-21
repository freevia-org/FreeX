using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Bridges Excel error codes that ClosedXML's XLError enum cannot represent.</summary>
internal static class XlsxExtendedErrorValues
{
    public static bool IsSupported(string? code) => code is not null &&
        (code.Equals("#SPILL!", StringComparison.OrdinalIgnoreCase) ||
         code.Equals("#CALC!", StringComparison.OrdinalIgnoreCase) ||
         code.Equals("#FIELD!", StringComparison.OrdinalIgnoreCase) ||
         code.Equals("#CONNECT!", StringComparison.OrdinalIgnoreCase) ||
         code.Equals("#UNKNOWN!", StringComparison.OrdinalIgnoreCase) ||
         code.Equals("#BLOCKED!", StringComparison.OrdinalIgnoreCase) ||
         code.Equals("#GETTING_DATA", StringComparison.OrdinalIgnoreCase));

    public static void Save(Stream package, Workbook workbook, XlsxWorkbookWorksheetPathMap? paths)
    {
        if (paths is null)
            return;

        using var session = new XlsxWorksheetXmlEditSession(package, paths);
        foreach (var sheet in workbook.Sheets)
        {
            var errors = sheet.GetOccupiedCellMap()
                .Where(pair => !pair.Value.HasFormula && pair.Value.Value is ErrorValue error && IsSupported(error.Code))
                .ToDictionary(pair => pair.Key, pair => ((ErrorValue)pair.Value.Value).Code);
            if (errors.Count == 0 || !session.TryGetWorksheet(sheet, out var edit))
                continue;

            var ns = edit.Root.Name.Namespace;
            var changed = false;
            foreach (var cell in edit.Root.Element(ns + "sheetData")?.Elements(ns + "row").Elements(ns + "c") ?? [])
            {
                if (!CellAddress.TryParse(cell.Attribute("r")?.Value ?? "", sheet.Id, out var address) ||
                    !errors.TryGetValue((address.Row, address.Col), out var code))
                    continue;

                // ClosedXML emitted a text placeholder. Replace only this modeled error cell;
                // identical literal text remains a string and other cell metadata is retained.
                cell.SetAttributeValue("t", "e");
                cell.Elements(ns + "is").Remove();
                cell.Elements(ns + "v").Remove();
                cell.AddFirst(new XElement(ns + "v", code));
                changed = true;
            }
            if (changed)
                session.MarkDirty(edit);
        }
    }
}
