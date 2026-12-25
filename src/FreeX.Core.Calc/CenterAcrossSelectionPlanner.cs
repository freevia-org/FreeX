using FreeX.Core.Model;

namespace FreeX.Core.Calc;

public static class CenterAcrossSelectionPlanner
{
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
