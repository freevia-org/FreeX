using FreeX.Core.Model;

namespace FreeX.Core.Calc;

public static class CenterAcrossSelectionPlanner
{
    /// <summary>Returns the span only for its value-bearing anchor.</summary>
    public static GridRange? Resolve(Workbook workbook, Sheet sheet, uint row, uint column)
    {
        if (row is 0 or > CellAddress.MaxRow || column is 0 or > CellAddress.MaxCol ||
            sheet.GetValue(row, column) is BlankValue)
            return null;

        if (FindSpan(workbook, sheet, row, column) is not { } span || span.Start != column)
            return null;

        return new GridRange(new CellAddress(sheet.Id, row, span.Start), new CellAddress(sheet.Id, row, span.End));
    }

    /// <summary>Projects a complete span to its displayed width, rejecting incomplete panes.</summary>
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

    /// <summary>Find the value cell and adjacent empty cells sharing center-across alignment.</summary>
    public static (uint Start, uint End)? FindSpan(Workbook workbook, Sheet sheet, uint row, uint column)
    {
        bool Participates(uint col) =>
            sheet.GetMergeRegion(new CellAddress(sheet.Id, row, col)) is null &&
            workbook.GetStyle(sheet.GetEffectiveStyleId(row, col)).HorizontalAlignment == HorizontalAlignment.CenterAcrossSelection;

        bool HasContent(uint col)
        {
            var cell = sheet.GetCell(new CellAddress(sheet.Id, row, col));
            return cell is not null && (cell.HasFormula ||
                cell.Value is not BlankValue && cell.Value is not TextValue { Value.Length: 0 }) ||
                cell is null && sheet.HasSpillValues && sheet.GetValue(row, col) is not BlankValue;
        }

        if (!Participates(column))
            return null;
        var start = column;
        while (!HasContent(start))
        {
            if (start == 1 || !Participates(start - 1))
                return null;
            start--;
        }
        var end = start;
        while (end < CellAddress.MaxCol && Participates(end + 1) && !HasContent(end + 1))
            end++;
        return (start, end);
    }
}
