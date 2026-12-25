using FreeX.Core.Model;

namespace FreeX.Core.Calc;

/// <summary>Resolves the logical, unmerged span used by a center-across-selection cell.</summary>
public static class CenterAcrossSelectionPlanner
{
    /// <summary>
    /// Projects a logical span to a width when every column is available in the current
    /// rendering band. Return false for a partial band rather than centering in a cropped
    /// span. The width provider returns zero for hidden columns and null for unavailable ones.
    /// </summary>
    public static bool TryGetWidth(GridRange span, Func<uint, double?> getColumnWidth, out double width)
    {
        ArgumentNullException.ThrowIfNull(getColumnWidth);
        width = 0;
        if (span.Start.Row != span.End.Row || span.Start.Col > span.End.Col)
            return false;

        for (var col = span.Start.Col; col <= span.End.Col; col++)
        {
            if (getColumnWidth(col) is not { } columnWidth || !double.IsFinite(columnWidth) || columnWidth < 0)
            {
                width = 0;
                return false;
            }
            width += columnWidth;
        }
        return width > 0;
    }

    /// <summary>
    /// A populated cell owns the consecutive blank cells to its right that carry the same
    /// alignment. Another value, formula, merge, or different alignment terminates the span.
    /// Hidden columns remain part of the logical span; their displayed width is resolved by
    /// the renderer. The search is bounded by the worksheet's last column.
    /// </summary>
    public static GridRange? Resolve(Workbook workbook, Sheet sheet, uint row, uint column)
    {
        if (row is 0 or > CellAddress.MaxRow || column is 0 or > CellAddress.MaxCol)
            return null;

        var cell = sheet.GetCell(row, column);
        if (cell is null || sheet.GetValue(row, column) is BlankValue ||
            workbook.GetStyle(sheet.GetEffectiveStyleId(row, column)).HorizontalAlignment != HorizontalAlignment.CenterAcrossSelection ||
            sheet.GetMergeRegion(new CellAddress(sheet.Id, row, column)) is not null)
            return null;

        var end = column;
        while (end < CellAddress.MaxCol)
        {
            var next = end + 1;
            if (sheet.GetCell(row, next)?.HasFormula == true ||
                sheet.GetValue(row, next) is not BlankValue ||
                sheet.GetMergeRegion(new CellAddress(sheet.Id, row, next)) is not null ||
                workbook.GetStyle(sheet.GetEffectiveStyleId(row, next)).HorizontalAlignment != HorizontalAlignment.CenterAcrossSelection)
                break;
            end = next;
        }

        return new GridRange(new CellAddress(sheet.Id, row, column), new CellAddress(sheet.Id, row, end));
    }
}
