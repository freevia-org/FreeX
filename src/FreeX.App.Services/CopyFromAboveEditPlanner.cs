using FreeX.App.Presentation;
using FreeX.App.Presentation.Editing;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public static class CopyFromAboveEditPlanner
{
    // The shortcut starts an ordinary edit. The caller owns focus and commit/cancel;
    // planning must not change the destination or shift the source formula.
    public static string? CreateText(Sheet sheet, CellAddress target, CopyFromAboveMode mode,
        bool useR1C1ReferenceStyle)
    {
        if (CopyFromAbovePlanner.CreateEdit(sheet, target, mode) is not { } edit)
            return null;

        var cell = edit.NewCell;
        if (cell.HasFormula)
            return SpreadsheetDisplayFormatter.FormatFormulaBarText(cell, target, useR1C1ReferenceStyle);

        if (cell.Value is TextValue text &&
            (text.Value.StartsWith('=') || text.Value.StartsWith('\'') ||
             CellEntryParser.ParseScalarValue(text.Value) is not TextValue))
            return "'" + text.Value;

        return SpreadsheetDisplayFormatter.FormatCellValue(cell.Value);
    }
}
