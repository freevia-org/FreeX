using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Reads the displayed value and effective formatting for a picture of a range.</summary>
public static class PictureCellSnapshotBuilder
{
    public static PictureCellSnapshot Build(Workbook workbook, Sheet sheet, uint row, uint col, uint rowOffset, uint columnOffset)
    {
        var style = workbook.GetStyle(sheet.GetEffectiveStyleId(row, col));
        var value = sheet.GetValue(row, col);
        return new PictureCellSnapshot(
            rowOffset, columnOffset,
            NumberFormatter.Format(value, style.NumberFormat, workbook.Uses1904DateSystem),
            style.Clone(),
            value is NumberValue or DateTimeValue);
    }
}
