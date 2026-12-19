using FreeX.Core.Model;

namespace FreeX.App.Services;

public static class AutoSumFormulaPlanner
{
    public static bool TryCreatePlan(Sheet? sheet, string functionName, GridRange selection, out AutoSumFormulaPlan plan)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);

        if (TryGetSelectionTarget(sheet, selection, out var target, out var sumRange))
        {
            var formula = sumRange is { } explicitSumRange
                ? BuildFunctionFormula(functionName, explicitSumRange.Start.Col, explicitSumRange.Start.Row, explicitSumRange.End.Col, explicitSumRange.End.Row)
                : selection.CellCount > 1
                    ? BuildFunctionFormula(functionName, selection.Start.Col, selection.Start.Row, selection.End.Col, selection.End.Row)
                    : BuildFormula(sheet, functionName, target);
            plan = new AutoSumFormulaPlan(target, formula);
            return true;
        }

        plan = default;
        return false;
    }

    /// <summary>Plans a total for each populated column or row of a rectangular selection.</summary>
    public static bool TryCreatePlans(Sheet? sheet, string functionName, GridRange selection, out IReadOnlyList<AutoSumFormulaPlan> plans)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);
        if (TryCreateBlankSelectionPlans(sheet, functionName, selection, out plans))
            return true;
        if (sheet is not null && selection.RowCount > 1 && selection.ColCount > 1)
        {
            // Work with occupied cells so selecting entire rows or columns remains sparse.
            // A formula returning blank still owns its cell and must never be overwritten.
            var occupied = sheet.EnumerateValueBearingCells().Where(selection.Contains)
                .Concat(sheet.EnumerateFormulaCells().Where(selection.Contains)).Distinct().ToArray();
            var bottomBlank = !occupied.Any(address => address.Row == selection.End.Row);
            var rightBlank = !occupied.Any(address => address.Col == selection.End.Col);
            var data = occupied.Where(address =>
            {
                var value = sheet.GetValue(address);
                return value is NumberValue || functionName.Equals("COUNTA", StringComparison.OrdinalIgnoreCase) && value is not BlankValue;
            }).ToArray();

            // Prefer a selected blank totals row, then a blank totals column, then
            // append a row. Existing populated cells are never overwritten.
            var lastDataRow = bottomBlank ? selection.End.Row - 1 : selection.End.Row;
            var lastDataCol = rightBlank ? selection.End.Col - 1 : selection.End.Col;
            var linePlans = new List<AutoSumFormulaPlan>();
            if (bottomBlank || !rightBlank)
            {
                if (!bottomBlank && selection.End.Row == CellAddress.MaxRow)
                {
                    plans = [];
                    return false;
                }
                var targetRow = bottomBlank ? selection.End.Row : selection.End.Row + 1;
                foreach (var col in data.Where(address => address.Row <= lastDataRow && address.Col <= lastDataCol)
                    .Select(address => address.Col).Distinct().Order())
                    linePlans.Add(new(new CellAddress(selection.Start.Sheet, targetRow, col),
                        BuildFunctionFormula(functionName, col, selection.Start.Row, col, lastDataRow)));
            }
            else
            {
                foreach (var row in data.Where(address => address.Row <= lastDataRow && address.Col <= lastDataCol)
                    .Select(address => address.Row).Distinct().Order())
                    linePlans.Add(new(new CellAddress(selection.Start.Sheet, row, selection.End.Col),
                        BuildFunctionFormula(functionName, selection.Start.Col, row, lastDataCol, row)));
            }

            // Retain the single aggregate behavior for a block with only one numeric line.
            if (linePlans.Count > 1)
            {
                plans = linePlans;
                return true;
            }
        }

        if (TryCreatePlan(sheet, functionName, selection, out var plan))
        {
            plans = [plan];
            return true;
        }

        plans = [];
        return false;
    }

    /// <summary>
    /// Excel's AutoSum over a selection of blank cells fills every one of them: a blank row
    /// under numbers gets a total per column, a blank column beside numbers a total per row.
    /// </summary>
    public static bool TryCreateBlankSelectionPlans(Sheet? sheet, string functionName, GridRange selection, out IReadOnlyList<AutoSumFormulaPlan> plans)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);
        plans = [];
        if (sheet is null || selection.CellCount < 2 || selection.CellCount > 4096)
            return false;

        var built = new List<AutoSumFormulaPlan>();
        foreach (var cell in selection.AllCells())
        {
            if (sheet.GetCell(cell) is { } existing && (existing.HasFormula || existing.Value is not BlankValue))
                return false;
            if (TryBuildFormula(sheet, functionName, cell) is not { } formula)
                return false;
            built.Add(new AutoSumFormulaPlan(cell, formula));
        }

        plans = built;
        return true;
    }

    public static string BuildFormula(Sheet? sheet, string functionName, CellAddress address)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);

        if (sheet is null)
            return BuildFallbackFormula(functionName, address);

        return TryBuildFormula(sheet, functionName, address) ?? BuildFallbackFormula(functionName, address);
    }

    private static string? TryBuildFormula(Sheet sheet, string functionName, CellAddress address)
    {
        // Only SUM treats an existing total as an edge; AVERAGE, MAX and the rest take the whole run.
        var stopAtTotals = string.Equals(functionName, "SUM", StringComparison.OrdinalIgnoreCase);
        var topRow = FindTopNumericRow(sheet, address, stopAtTotals);
        if (topRow == address.Row && stopAtTotals && TryBuildSumOfTotalsAbove(sheet, address) is { } sumOfTotals)
            return sumOfTotals;

        // Excel steps over one empty cell right above (a blank total row) and takes the numbers
        // above it: =MAX(C2:C5) from C6 when C5 is empty.
        if (topRow == address.Row && address.Row > 2 && sheet.GetValue(address.Row - 1, address.Col) is null or BlankValue)
        {
            var blankRow = new CellAddress(address.Sheet, address.Row - 1, address.Col);
            var topAboveBlank = FindTopNumericRow(sheet, blankRow, stopAtTotals);
            // Two rows under a total (one blank between), Excel sums the total: =SUM(B5) from B7.
            if (topAboveBlank == blankRow.Row && stopAtTotals && TryBuildSumOfTotalsAbove(sheet, blankRow) is { } totalsAboveBlank)
                return totalsAboveBlank;
            if (topAboveBlank < blankRow.Row)
                return BuildFunctionFormula(functionName, address.Col, topAboveBlank, address.Col, blankRow.Row);
        }

        if (topRow == address.Row)
        {
            var leftCol = FindLeftNumericColumn(sheet, address, stopAtTotals);
            if (leftCol < address.Col)
                return BuildFunctionFormula(functionName, leftCol, address.Row, address.Col - 1, address.Row);
        }

        return topRow < address.Row
            ? BuildFunctionFormula(functionName, address.Col, topRow, address.Col, address.Row - 1)
            : null;
    }

    private static string BuildFallbackFormula(string functionName, CellAddress address) =>
        BuildFunctionFormula(functionName, address.Col, Math.Max(1, address.Row - 1), address.Col, address.Row);

    /// <summary>
    /// Directly under a total, Excel's AutoSum adds up the totals in the numbers above
    /// (=SUM(B5), or =SUM(B4,B7) for several), not the detail rows again.
    /// </summary>
    private static string? TryBuildSumOfTotalsAbove(Sheet sheet, CellAddress address)
    {
        if (address.Row <= 1 || !IsAggregateFormulaCell(sheet.GetCell(address.Row - 1, address.Col)))
            return null;

        var rows = new List<uint>();
        for (var row = address.Row - 1; row >= 1 && sheet.GetValue(row, address.Col) is NumberValue; row--)
        {
            if (IsAggregateFormulaCell(sheet.GetCell(row, address.Col)))
                rows.Add(row);
        }

        rows.Reverse();
        var column = CellAddress.NumberToColumnName(address.Col);
        return $"SUM({string.Join(",", rows.Select(row => $"{column}{row}"))})";
    }

    private static uint FindTopNumericRow(Sheet sheet, CellAddress address, bool stopAtTotals = true)
    {
        var topRow = address.Row;
        while (topRow > 1)
        {
            var candidateRow = topRow - 1;
            if (sheet.GetValue(candidateRow, address.Col) is not NumberValue)
                break;

            // Excel stops AutoSum's upward scan at a pre-existing subtotal row instead of walking
            // through it and re-summing the same data twice: a cell whose own formula is itself an
            // aggregate (SUM/SUBTOTAL) becomes the boundary, matching Excel's "use the total above as
            // the edge" behavior rather than folding that total's source range into the new formula.
            if (stopAtTotals && IsAggregateFormulaCell(sheet.GetCell(candidateRow, address.Col)))
                break;

            topRow--;
        }

        return topRow;
    }

    private static bool IsAggregateFormulaCell(Cell? cell)
    {
        if (cell?.FormulaText is not { } formulaText)
            return false;

        var trimmed = formulaText.TrimStart();
        return trimmed.StartsWith("SUM(", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("SUBTOTAL(", StringComparison.OrdinalIgnoreCase);
    }

    private static uint FindLeftNumericColumn(Sheet sheet, CellAddress address, bool stopAtTotals = true)
    {
        var leftCol = address.Col;
        while (leftCol > 1)
        {
            var candidateCol = leftCol - 1;
            if (sheet.GetValue(address.Row, candidateCol) is not NumberValue)
                break;

            // Mirror FindTopNumericRow: stop the leftward scan at a pre-existing aggregate
            // formula cell (SUM/SUBTOTAL) instead of walking through it and re-summing the same
            // data it already totals, matching Excel's "use the total as the edge" behavior on
            // the horizontal axis too.
            if (stopAtTotals && IsAggregateFormulaCell(sheet.GetCell(address.Row, candidateCol)))
                break;

            leftCol--;
        }

        return leftCol;
    }

    private static string BuildFunctionFormula(string functionName, uint startCol, uint startRow, uint endCol, uint endRow) =>
        $"{functionName}({FormatRange(startCol, startRow, endCol, endRow)})";

    private static string FormatRange(uint startCol, uint startRow, uint endCol, uint endRow) =>
        $"{CellAddress.NumberToColumnName(startCol)}{startRow}:{CellAddress.NumberToColumnName(endCol)}{endRow}";

    private static bool TryGetSelectionTarget(Sheet? sheet, GridRange selection, out CellAddress target, out GridRange? sumRange)
    {
        sumRange = null;

        if (selection.CellCount == 1)
        {
            target = selection.Start;
            return true;
        }

        if (selection.RowCount == 1)
        {
            // Excel's classic AutoSum workflow: select the numbers plus a trailing blank cell
            // (e.g. A1:D1 with D1 blank) and Alt+= fills the SUM directly into that blank cell
            // instead of appending a new formula past the selection's edge.
            if (sheet is not null && TryGetBlankTrailingSumRange(
                    sheet,
                    selection,
                    new CellAddress(selection.Start.Sheet, selection.Start.Row, selection.End.Col - 1),
                    out var horizontalSumRange))
            {
                target = selection.End;
                sumRange = horizontalSumRange;
                return true;
            }

            if (selection.End.Col >= CellAddress.MaxCol)
            {
                target = default;
                return false;
            }

            target = new CellAddress(selection.Start.Sheet, selection.Start.Row, selection.End.Col + 1);
            return true;
        }

        if (selection.ColCount == 1 && sheet is not null && TryGetBlankTrailingSumRange(
                sheet,
                selection,
                new CellAddress(selection.Start.Sheet, selection.End.Row - 1, selection.Start.Col),
                out var verticalSumRange))
        {
            target = selection.End;
            sumRange = verticalSumRange;
            return true;
        }

        if (selection.End.Row >= CellAddress.MaxRow)
        {
            target = default;
            return false;
        }

        target = new CellAddress(selection.Start.Sheet, selection.End.Row + 1, selection.Start.Col);
        return true;
    }

    /// <summary>
    /// When the selection's own trailing cell (its last cell in the direction of the selection)
    /// is blank and the rest of the selection actually contains numbers, Excel treats that blank
    /// cell as the AutoSum destination rather than appending a formula outside the selection. A
    /// wholly-blank selection (no numbers anywhere) does not qualify -- that keeps falling
    /// through to the append-past-the-selection behavior, matching Excel's own AutoSum, which
    /// only substitutes into the trailing blank when there is something to sum.
    /// </summary>
    private static bool TryGetBlankTrailingSumRange(Sheet sheet, GridRange selection, CellAddress candidateSumEnd, out GridRange sumRange)
    {
        sumRange = default;

        if (sheet.GetValue(selection.End) is not BlankValue || sheet.GetCell(selection.End)?.FormulaText is not null)
            return false;

        var candidateRange = new GridRange(selection.Start, candidateSumEnd);
        var containsNumber = false;
        foreach (var cell in candidateRange.AllCells())
        {
            if (sheet.GetValue(cell) is NumberValue)
            {
                containsNumber = true;
                break;
            }
        }

        if (!containsNumber)
            return false;

        sumRange = candidateRange;
        return true;
    }
}

public readonly record struct AutoSumFormulaPlan(CellAddress Target, string Formula);
