using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Reads the displayed value and effective formatting for a picture of a range.</summary>
public static class PictureCellSnapshotBuilder
{
    public static ConditionalFormatEvaluationSession? CreateFormatSession(Workbook workbook, Sheet sheet) =>
        sheet.ConditionalFormats.Count == 0 ? null : new(sheet, workbook, sheet.GetOccupiedCellMap());

    public static PictureCellSnapshot Build(Workbook workbook, Sheet sheet, uint row, uint col, uint rowOffset, uint columnOffset,
        ConditionalFormatEvaluationSession? formats = null)
    {
        var style = workbook.GetStyle(sheet.GetEffectiveStyleId(row, col));
        var value = sheet.GetValue(row, col);
        if (formats is not null)
            style = formats.EvaluateEffectiveStyle(new CellAddress(sheet.Id, row, col), value, style);
        var address = new CellAddress(sheet.Id, row, col);
        return new PictureCellSnapshot(
            rowOffset, columnOffset,
            NumberFormatter.Format(value, style.NumberFormat, workbook.Uses1904DateSystem),
            style.Clone(),
            value is NumberValue or DateTimeValue)
        {
            ConditionalIcon = formats?.EvaluateEffectiveIcon(address, value),
            ConditionalDataBar = formats?.EvaluateEffectiveDataBar(address, value)
        };
    }
}
