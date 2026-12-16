using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.TableUI;

/// <summary>
/// UI-free planning for creating structured tables. Shells own dialogs, prompts, and status text;
/// this planner owns source-range expansion and command construction so insert-table and
/// format-as-table behavior stays aligned across renderers.
/// </summary>
public static class TableCreationPlanner
{
    public static GridRange PlanSourceRange(Sheet sheet, GridRange selectedRange)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        if (IsValidExplicitTableRange(selectedRange))
            return selectedRange;

        return ExcludeTrailingTotalsRow(sheet, ExpandToCurrentRegion(sheet, selectedRange));
    }

    // Excel's Create Table guess leaves out a last row that totals the columns above it
    // (=SUM(B2:B4), =AVERAGE(...), =MAX(...)), so the table covers only the data; a last row of
    // plain values, or of formulas like =B2+B3+B4, stays in. Checked against desktop Excel.
    private static readonly HashSet<string> TotalsFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "SUM", "AVERAGE", "MIN", "MAX", "COUNT", "COUNTA", "SUBTOTAL", "AGGREGATE", "PRODUCT", "MEDIAN",
        "STDEV", "STDEV.S", "STDEV.P", "VAR", "VAR.S", "VAR.P",
    };

    private static readonly System.Text.RegularExpressions.Regex TotalsFormula = new(
        @"^\s*(?:_xlfn\.)?(?<fn>[A-Z][A-Z.]*)\s*\(\s*(?:\d+\s*,\s*)?\$?(?<c1>[A-Z]{1,3})\$?(?<r1>\d+)\s*:\s*\$?(?<c2>[A-Z]{1,3})\$?(?<r2>\d+)\s*\)\s*$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static GridRange ExcludeTrailingTotalsRow(Sheet sheet, GridRange range)
    {
        // Keep a header row and at least one data row.
        if (range.End.Row < range.Start.Row + 2)
            return range;

        var lastRow = range.End.Row;
        for (var col = range.Start.Col; col <= range.End.Col; col++)
        {
            if (sheet.GetCell(lastRow, col)?.FormulaText is not { } formula)
                continue;

            var match = TotalsFormula.Match(formula);
            if (!match.Success || !TotalsFunctions.Contains(match.Groups["fn"].Value))
                continue;

            var columnName = CellAddress.NumberToColumnName(col);
            if (!string.Equals(match.Groups["c1"].Value, columnName, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(match.Groups["c2"].Value, columnName, StringComparison.OrdinalIgnoreCase) ||
                !uint.TryParse(match.Groups["r2"].Value, out var endRow) || endRow >= lastRow ||
                !uint.TryParse(match.Groups["r1"].Value, out var startRow) || startRow < range.Start.Row)
            {
                continue;
            }

            return new GridRange(range.Start, new CellAddress(range.End.Sheet, lastRow - 1, range.End.Col));
        }

        return range;
    }

    public static GridRange ExpandToCurrentRegion(Sheet sheet, GridRange seedRange)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        if (sheet.GetUsedRange() is not { } usedRange)
            return seedRange;

        if (!HasAnyValueInRange(sheet, seedRange) &&
            (HasBlankSeedRowBoundary(sheet, seedRange, usedRange) ||
             HasBlankSeedColumnBoundary(sheet, seedRange, usedRange)))
        {
            return seedRange;
        }

        var top = seedRange.Start.Row;
        var bottom = seedRange.End.Row;
        var left = seedRange.Start.Col;
        var right = seedRange.End.Col;

        var changed = true;
        while (changed)
        {
            changed = false;

            while (top > usedRange.Start.Row && HasAnyValueInRow(sheet, top - 1, left, right))
            {
                top--;
                changed = true;
            }

            while (bottom < usedRange.End.Row && HasAnyValueInRow(sheet, bottom + 1, left, right))
            {
                bottom++;
                changed = true;
            }

            while (left > usedRange.Start.Col && HasAnyValueInColumn(sheet, left - 1, top, bottom))
            {
                left--;
                changed = true;
            }

            while (right < usedRange.End.Col && HasAnyValueInColumn(sheet, right + 1, top, bottom))
            {
                right++;
                changed = true;
            }
        }

        return new GridRange(
            new CellAddress(seedRange.Start.Sheet, top, left),
            new CellAddress(seedRange.Start.Sheet, bottom, right));
    }

    public static bool HasCompleteHeaderRow(Sheet sheet, GridRange range)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        for (var col = range.Start.Col; col <= range.End.Col; col++)
        {
            if (IsBlank(sheet.GetValue(range.Start.Row, col)))
                return false;
        }

        return true;
    }

    public static CreateStructuredTableCommand BuildInsertCommand(
        SheetId sheetId,
        GridRange range,
        bool firstRowHasHeaders) =>
        new(sheetId, range, styleName: null, firstRowHasHeaders: firstRowHasHeaders);

    public static CreateStyledStructuredTableCommand BuildStyledCommand(
        SheetId sheetId,
        GridRange range,
        string? styleName,
        bool firstRowHasHeaders,
        StructuredTableStyleBanding banding) =>
        new(
            sheetId,
            range,
            styleName,
            firstRowHasHeaders,
            banding);

    public static bool IsBlank(ScalarValue value) =>
        value is BlankValue;

    private static bool IsValidExplicitTableRange(GridRange range) =>
        range.RowCount >= 2;

    private static bool HasAnyValueInRange(Sheet sheet, GridRange range)
    {
        for (var row = range.Start.Row; row <= range.End.Row; row++)
        {
            for (var col = range.Start.Col; col <= range.End.Col; col++)
            {
                if (!IsBlank(sheet.GetValue(row, col)))
                    return true;
            }
        }

        return false;
    }

    private static bool HasBlankSeedRowBoundary(Sheet sheet, GridRange seedRange, GridRange usedRange)
    {
        for (var row = seedRange.Start.Row; row <= seedRange.End.Row; row++)
        {
            if (!HasAnyValueInRow(sheet, row, usedRange.Start.Col, usedRange.End.Col))
                return true;
        }

        return false;
    }

    private static bool HasBlankSeedColumnBoundary(Sheet sheet, GridRange seedRange, GridRange usedRange)
    {
        for (var col = seedRange.Start.Col; col <= seedRange.End.Col; col++)
        {
            if (!HasAnyValueInColumn(sheet, col, usedRange.Start.Row, usedRange.End.Row))
                return true;
        }

        return false;
    }

    private static bool HasAnyValueInRow(Sheet sheet, uint row, uint startCol, uint endCol)
    {
        for (var col = startCol; col <= endCol; col++)
        {
            if (!IsBlank(sheet.GetValue(row, col)))
                return true;
        }

        return false;
    }

    private static bool HasAnyValueInColumn(Sheet sheet, uint col, uint startRow, uint endRow)
    {
        for (var row = startRow; row <= endRow; row++)
        {
            if (!IsBlank(sheet.GetValue(row, col)))
                return true;
        }

        return false;
    }
}
