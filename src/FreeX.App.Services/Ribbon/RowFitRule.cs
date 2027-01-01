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
    /// pending format). Rows already at their fitted height get none. Given the
    /// <paramref name="workbook"/>, many rows are measured from the cells the sheet holds, and a cell
    /// that is not <paramref name="isPending"/> and can only be one line at the Normal size (no wrap,
    /// no rotation, no larger font, no line break) is not measured: it cannot make the row taller
    /// than the default, below which no row is fitted.
    /// </summary>
    public static IReadOnlyList<IWorkbookCommand> CreateRefitCommands(
        Sheet sheet,
        IEnumerable<uint> rows,
        Func<uint, uint, AutoFitCellText?> getDisplayText,
        double minimumHeight = 0,
        Workbook? workbook = null,
        Func<uint, uint, bool>? isPending = null)
    {
        var commands = new List<IWorkbookCommand>();
        var targetRows = rows.Distinct()
            .Where(row => !sheet.IsRowEffectivelyHidden(row) && IsFitted(sheet, row))
            .Order()
            .ToList();
        if (targetRows.Count == 0)
            return commands;

        var measured = workbook is not null && targetRows.Count > 16
            ? MeasureFromHeldCells(workbook, sheet, targetRows, getDisplayText, isPending ?? ((_, _) => false))
            : null;
        var usedRange = measured is null ? sheet.GetUsedRange() : null;
        var runs = new List<(uint Start, uint End, double? Height)>();
        foreach (var row in targetRows)
        {
            double size;
            if (measured is not null)
                size = measured.TryGetValue(row, out var rowSize) ? rowSize : 0;
            else
            {
                var wholeRow = new GridRange(new CellAddress(sheet.Id, row, 1), new CellAddress(sheet.Id, row, CellAddress.MaxCol));
                var plans = RowColumnSizingPlanner.PlanAutoFitRowHeights(sheet, wholeRow, usedRange, getDisplayText, sheet.DefaultRowHeight);
                size = plans.Count == 1 ? plans[0].Size : 0;
            }
            // FreeX's estimate of one line of text can fall a pixel short of the default height;
            // a row is not fitted below it.
            var fitted = Math.Max(Math.Max(minimumHeight, sheet.DefaultRowHeight), size);
            var current = sheet.RowHeights.GetValueOrDefault(row, sheet.DefaultRowHeight);
            var atDefault = Math.Abs(fitted - sheet.DefaultRowHeight) < 0.5;
            if (atDefault ? !sheet.RowHeights.ContainsKey(row) : Math.Abs(fitted - current) < 0.5 && sheet.AutoFitRowHeights.Contains(row))
                continue;

            double? height = atDefault ? null : fitted;
            // Adjacent rows fitted to the same height share one command: each command snapshots the
            // sheet's row state, so one per row is slow on a long column.
            if (runs.Count > 0 && runs[^1].End + 1 == row && Nullable.Equals(runs[^1].Height, height))
                runs[^1] = (runs[^1].Start, row, height);
            else
                runs.Add((row, row, height));
        }

        foreach (var (start, end, height) in runs)
            commands.Add(new SetRowHeightCommand(sheet.Id, start, end, height, fitted: true));
        return commands;
    }

    private static Dictionary<uint, double> MeasureFromHeldCells(
        Workbook workbook,
        Sheet sheet,
        IReadOnlyList<uint> rows,
        Func<uint, uint, AutoFitCellText?> getDisplayText,
        Func<uint, uint, bool> isPending)
    {
        var wanted = rows.ToHashSet();
        var normalSize = workbook.GetStyle(StyleId.Default).FontSize;
        var plainStyles = new Dictionary<StyleId, bool>();
        var texts = new Dictionary<uint, List<AutoFitCellText>>();
        foreach (var ((row, col), _) in sheet.GetOccupiedCellMap())
        {
            if (!wanted.Contains(row) || sheet.IsColEffectivelyHidden(col))
                continue;
            if (!isPending(row, col))
            {
                var styleId = sheet.GetEffectiveStyleId(row, col);
                if (!plainStyles.TryGetValue(styleId, out var plain))
                {
                    var style = workbook.GetStyle(styleId);
                    plainStyles[styleId] = plain = !style.WrapText && style.TextRotation == 0 && (style.FontSize <= 0 || style.FontSize <= normalSize);
                }
                if (plain && !(sheet.GetValue(row, col) is TextValue { Value: var text } && text.Contains('\n')))
                    continue;
            }
            if (sheet.IsMerged(new CellAddress(sheet.Id, row, col)) || getDisplayText(row, col) is not { } cellText)
                continue;
            var width = sheet.ColumnWidths.TryGetValue(col, out var explicitWidth) ? explicitWidth : sheet.DefaultColumnWidth;
            if (!texts.TryGetValue(row, out var list))
                texts[row] = list = [];
            list.Add(cellText with { ColumnWidth = width });
        }

        return texts.ToDictionary(entry => entry.Key, entry => AutoFitSizingService.EstimateRowHeight(entry.Value, sheet.DefaultRowHeight));
    }

    /// <summary>
    /// Decides which row heights of a sheet from a file that does not say (<see cref="Sheet.RowFitUnknown"/>)
    /// are fitted. FreeX 0.9 grew any row too short for its wrapped or larger text, without marking
    /// it, and never shrank one. So a row taller than the default whose content needs more than the
    /// default, and not much less than the row has, is fitted: 0.9 would have grown it again. One
    /// whose content fits the default (a banner row of plain text, a row made taller by hand for one
    /// line) keeps its height, as does a spacer below the default. The allowance of a half covers
    /// 0.9's own estimate, which measured wrapped text taller than FreeX does now: 154.7 px in 0.9.1
    /// for text this version fits to 116 px.
    /// Measures only the rows taller than the default, from the cells the sheet holds, and changes
    /// the model directly: opening a file does not change it.
    /// </summary>
    public static void ResolveUnknownFits(Workbook workbook, Sheet sheet)
    {
        if (!sheet.RowFitUnknown)
            return;
        sheet.RowFitUnknown = false;

        var candidates = sheet.RowHeights
            .Where(entry => entry.Value > sheet.DefaultRowHeight + 0.5 && !sheet.AutoFitRowHeights.Contains(entry.Key) &&
                !sheet.IsRowEffectivelyHidden(entry.Key))
            .ToDictionary(entry => entry.Key, entry => entry.Value);
        if (candidates.Count == 0)
            return;

        var texts = new Dictionary<uint, List<AutoFitCellText>>();
        foreach (var ((row, col), cell) in sheet.GetOccupiedCellMap())
        {
            if (!candidates.ContainsKey(row) || sheet.IsColEffectivelyHidden(col) || sheet.IsMerged(new CellAddress(sheet.Id, row, col)))
                continue;
            var value = sheet.GetValue(row, col);
            if (value is BlankValue)
                continue;
            var style = workbook.GetStyle(sheet.GetEffectiveStyleId(row, col));
            var width = sheet.ColumnWidths.TryGetValue(col, out var explicitWidth) ? explicitWidth : sheet.DefaultColumnWidth;
            if (!texts.TryGetValue(row, out var list))
                texts[row] = list = [];
            list.Add(new AutoFitCellText(
                FreeX.Core.Formula.NumberFormatter.Format(value, style.NumberFormat),
                style.WrapText,
                width,
                style.TextRotation,
                style.FontSize,
                style.ResolveEffectiveFontName(workbook.Theme)));
        }

        foreach (var (row, rowTexts) in texts)
        {
            var fitted = AutoFitSizingService.EstimateRowHeight(rowTexts, sheet.DefaultRowHeight);
            if (fitted > sheet.DefaultRowHeight + 0.5 && candidates[row] <= fitted * 1.5 + 1)
                sheet.AutoFitRowHeights.Add(row);
        }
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
