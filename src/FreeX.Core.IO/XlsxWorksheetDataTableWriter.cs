using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Writes each registered What-If Data Table the way Excel does. FreeX holds a table body as
/// substituted formulas (=100*(1+A4)), which the full save writes as ordinary <c>&lt;f&gt;</c>
/// cells with cached values. Excel instead stores one <c>&lt;f t="dataTable" .../&gt;</c> on the
/// first result cell and only cached values in the rest, so it shows {=TABLE(,B1)} and keeps the
/// table live. Runs after <see cref="XlsxWorksheetFormulaCachedValueWriter"/>, so every body cell
/// already carries its cached <c>&lt;v&gt;</c>.
/// </summary>
internal static class XlsxWorksheetDataTableWriter
{
    public static void Save(
        Stream packageStream,
        Workbook workbook,
        XlsxWorkbookWorksheetPathMap? worksheetPathMap)
    {
        if (worksheetPathMap is null)
            return;

        using var session = new XlsxWorksheetXmlEditSession(packageStream, worksheetPathMap);
        foreach (var sheet in workbook.Sheets)
        {
            if (!sheet.HasDataTableRanges || !session.TryGetWorksheet(sheet, out var edit))
                continue;

            if (Apply(edit.Root, sheet))
                session.MarkDirty(edit);
        }
    }

    internal static bool Apply(XElement root, Sheet sheet)
    {
        var ns = root.Name.Namespace;
        if (root.Element(ns + "sheetData") is not { } sheetData)
            return false;

        var cells = new Dictionary<(uint Row, uint Col), XElement>();
        foreach (var cell in sheetData.Elements(ns + "row").Elements(ns + "c"))
        {
            if ((string?)cell.Attribute("r") is { } reference &&
                CellAddress.TryParse(reference, sheet.Id, out var address))
            {
                cells[(address.Row, address.Col)] = cell;
            }
        }

        var changed = false;
        foreach (var registration in sheet.DataTableRegistrations)
        {
            var body = registration.BodyRange;
            if (!cells.TryGetValue((body.Start.Row, body.Start.Col), out var firstCell))
                continue;

            for (var row = body.Start.Row; row <= body.End.Row; row++)
            {
                for (var col = body.Start.Col; col <= body.End.Col; col++)
                {
                    if (cells.TryGetValue((row, col), out var cell) && cell.Element(ns + "f") is { } formula)
                    {
                        formula.Remove();
                        changed = true;
                    }
                }
            }

            firstCell.AddFirst(XlsxDataTableFormula.FromRegistration(registration).ToElement(ns));
            changed = true;
        }

        return changed;
    }
}
