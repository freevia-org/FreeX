using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public static class WorkbookOpenNormalizer
{
    public static void ApplyTextWorkbookSheetName(Workbook workbook, string extension, string displayName)
    {
        if (workbook.Sheets.Count != 1 || !IsTextWorkbookExtension(extension))
            return;

        workbook.Sheets[0].Name = CreateExcelCompatibleSheetName(displayName);
    }

    /// <summary>
    /// Excel sizes every row that has no stored height (no <c>ht</c> in the file) to the tallest
    /// font in it when the file opens, so a 16 pt title row written by a script or another app
    /// comes up tall enough for its text. Rows with a stored height keep it, and only cells with a
    /// value count (merged cells are ignored, as in Excel's AutoFit).
    /// </summary>
    public static void ApplyAutoRowHeightsForLargerFonts(Workbook workbook)
    {
        foreach (var sheet in workbook.Sheets)
        {
            if (sheet.IsChartsheet)
                continue;

            // Only a font larger than the sheet's default font grows a row. A default 11 pt row in
            // a file whose default height is 14.5 pt (Excel's own files) must stay at that height,
            // not become a hand-sized 15 pt row that no longer auto-fits when its text later wraps
            // or turns.
            var defaultFontSize = workbook.GetStyle(StyleId.Default).FontSize;
            Dictionary<uint, double>? tallestFontByRow = null;
            foreach (var (address, cell) in sheet.EnumerateCells())
            {
                if (cell.Value is BlankValue || sheet.RowHeights.ContainsKey(address.Row))
                    continue;

                var fontSize = workbook.GetStyle(cell.StyleId).FontSize;
                if (fontSize <= 0 || fontSize <= defaultFontSize || sheet.IsMerged(address))
                    continue;

                tallestFontByRow ??= [];
                if (!tallestFontByRow.TryGetValue(address.Row, out var tallest) || fontSize > tallest)
                    tallestFontByRow[address.Row] = fontSize;
            }

            if (tallestFontByRow is null)
                continue;

            foreach (var (row, fontSize) in tallestFontByRow)
            {
                var height = Math.Min(
                    AutoFitSizingService.MaximumRowHeight,
                    Free.Shared.AppServices.FontSizePlanner.EstimateFittingRowHeight(fontSize));
                if (height > sheet.DefaultRowHeight)
                    sheet.RowHeights[row] = height;
            }
        }
    }

    public static bool IsTextWorkbookExtension(string extension) =>
        extension.Equals(".csv", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".txt", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".tsv", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".tab", StringComparison.OrdinalIgnoreCase);

    public static string CreateExcelCompatibleSheetName(string displayName)
    {
        var chars = displayName
            .Trim()
            .Select(ch => IsInvalidSheetNameCharacter(ch) ? '_' : ch)
            .ToArray();
        var sheetName = new string(chars).Trim();
        if (sheetName.Length == 0)
            sheetName = "Sheet1";
        // r194: text-element aware. A raw [..31] can leave half a surrogate pair, and a lone
        // surrogate in a sheet name aborts every later save to .xlsx. See SurrogateSafeTruncation.
        return sheetName.Length <= 31
            ? sheetName
            : Free.Shared.IO.SurrogateSafeTruncation.LimitToTextElements(sheetName, 31).Trim();
    }

    private static bool IsInvalidSheetNameCharacter(char ch) =>
        ch is ':' or '\\' or '/' or '?' or '*' or '[' or ']';
}
