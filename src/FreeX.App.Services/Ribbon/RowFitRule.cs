using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Ribbon;

/// <summary>
/// Excel's rule for a row's height after its cells change, shared by both apps. A row is fitted
/// when nobody set its height: it has no height of its own, or the one it has is the height its
/// content needed (<see cref="Sheet.AutoFitRowHeights"/>). Excel fits such a row again after an
/// edit, a format change, a paste or a fill in it, taller or shorter, and it stays fitted. A row
/// whose height was set by hand keeps it, and so does a hidden row. Checked in Excel: typing long
/// wrapped text into a fitted row grows it and typing short text shrinks it back; turning wrap off
/// shrinks it; a row set to 30pt stays 30pt either way; a merged cell does not count; AutoFit Row
/// Height makes a hand-set row fitted again.
/// </summary>
public static class RowFitRule
{
    /// <summary>Whether Excel fits the row to its content, rather than keeping a height set by hand.</summary>
    public static bool IsFitted(Sheet sheet, uint row) =>
        !sheet.RowHeights.ContainsKey(row) || sheet.AutoFitRowHeights.Contains(row);

    /// <summary>
    /// The commands that fit each fitted, visible row in <paramref name="rows"/> to its content,
    /// measured over the whole row with <paramref name="getDisplayText"/> (which may report a
    /// pending format). Rows already at their fitted height get none.
    /// </summary>
    public static IReadOnlyList<IWorkbookCommand> CreateRefitCommands(
        Sheet sheet,
        IEnumerable<uint> rows,
        Func<uint, uint, AutoFitCellText?> getDisplayText,
        double minimumHeight = 0)
    {
        var commands = new List<IWorkbookCommand>();
        var usedRange = sheet.GetUsedRange();
        foreach (var row in rows.Distinct().Order())
        {
            if (sheet.IsRowEffectivelyHidden(row) || !IsFitted(sheet, row))
                continue;

            var wholeRow = new GridRange(new CellAddress(sheet.Id, row, 1), new CellAddress(sheet.Id, row, CellAddress.MaxCol));
            var plans = RowColumnSizingPlanner.PlanAutoFitRowHeights(sheet, wholeRow, usedRange, getDisplayText, sheet.DefaultRowHeight);
            // FreeX's estimate of one line of text can fall a pixel short of the default height;
            // a row is not fitted below it.
            var fitted = Math.Max(Math.Max(minimumHeight, sheet.DefaultRowHeight), plans.Count == 1 ? plans[0].Size : 0);
            var current = sheet.RowHeights.GetValueOrDefault(row, sheet.DefaultRowHeight);
            var atDefault = Math.Abs(fitted - sheet.DefaultRowHeight) < 0.5;
            if (atDefault ? !sheet.RowHeights.ContainsKey(row) : Math.Abs(fitted - current) < 0.5 && sheet.AutoFitRowHeights.Contains(row))
                continue;

            commands.Add(new SetRowHeightCommand(sheet.Id, row, row, atDefault ? null : fitted, fitted: true));
        }

        return commands;
    }

    /// <summary>The rows of <paramref name="range"/> a refit looks at: those holding cells, not a whole column's million.</summary>
    public static IEnumerable<uint> RowsOf(Sheet sheet, GridRange range)
    {
        var used = sheet.GetUsedRange();
        var start = range.Start.Row;
        var end = range.End.Row;
        if (end - start > 10_000)
        {
            if (used is null)
                yield break;
            start = Math.Max(start, used.Value.Start.Row);
            end = Math.Min(end, used.Value.End.Row);
        }
        for (var row = start; row <= end && row >= start; row++)
            yield return row;
    }
}
