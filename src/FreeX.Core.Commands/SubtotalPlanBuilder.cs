using FreeX.Core.Model;

namespace FreeX.Core.Commands;

internal sealed record SubtotalPlan(
    IReadOnlyList<SubtotalInsertionPlan> GroupRows,
    SubtotalInsertionPlan? GrandTotalRow,
    IReadOnlyList<uint> PageBreakRows);

internal readonly record struct SubtotalInsertionPlan(
    uint InsertRow,
    string Label,
    uint FormulaStartRow,
    uint FormulaEndRow);

internal static class SubtotalPlanBuilder
{
    public static SubtotalPlan Build(
        Sheet sheet,
        GridRange range,
        uint groupByColumnOffset,
        bool pageBreakBetweenGroups,
        bool summaryBelowData,
        int functionNumber = 9)
    {
        var groups = GetGroups(sheet, range, groupByColumnOffset, summaryBelowData);
        var caption = FunctionCaption(functionNumber);
        // A previous (non-replacing) pass leaves its Grand Total as the range's last row; the new grand
        // total goes directly above it (Excel, verified via COM) instead of after it.
        var priorGrandTotalAtEnd = groups.Count > 0 && range.RowCount > 2 &&
            SubtotalRowFinder.Find(sheet, range.Start.Sheet, range).Contains(range.End.Row);
        // When that prior grand total already uses this pass's function, Excel keeps it as the one
        // grand total (its range simply grows with the inserted rows) instead of adding a second one.
        var keepPriorGrandTotal = priorGrandTotalAtEnd && PriorGrandUsesFunction(sheet, range, functionNumber);
        return summaryBelowData
            ? BuildSummaryBelowPlan(range, groups, pageBreakBetweenGroups, caption, priorGrandTotalAtEnd, keepPriorGrandTotal)
            : BuildSummaryAbovePlan(range, groups, pageBreakBetweenGroups, caption);
    }

    private static bool PriorGrandUsesFunction(Sheet sheet, GridRange range, int functionNumber)
    {
        for (var col = range.Start.Col; col <= range.End.Col; col++)
        {
            var formula = sheet.GetCell(range.End.Row, col)?.FormulaText;
            if (formula is null || !formula.StartsWith("SUBTOTAL(", StringComparison.OrdinalIgnoreCase))
                continue;
            var comma = formula.IndexOf(',');
            if (comma > 9 && int.TryParse(formula.AsSpan(9, comma - 9), out var existing))
                return existing % 100 == functionNumber % 100;
        }

        return false;
    }

    /// <summary>The word Excel puts after the group label ("a Count", "Grand Average"); Sum keeps "Total".</summary>
    internal static string FunctionCaption(int functionNumber) => (functionNumber % 100) switch
    {
        1 => "Average",
        2 or 3 => "Count",
        4 => "Max",
        5 => "Min",
        6 => "Product",
        7 => "StdDev",
        8 => "StdDevp",
        10 => "Var",
        11 => "Varp",
        _ => "Total",
    };

    public static string BuildSubtotalFormula(int functionNumber, uint column, uint formulaStartRow, uint formulaEndRow)
    {
        var subtotalColumnName = CellAddress.NumberToColumnName(column);
        return $"SUBTOTAL({functionNumber},{subtotalColumnName}{formulaStartRow}:{subtotalColumnName}{formulaEndRow})";
    }

    private static SubtotalPlan BuildSummaryBelowPlan(
        GridRange range,
        IReadOnlyList<GroupSpan> groups,
        bool pageBreakBetweenGroups,
        string caption,
        bool priorGrandTotalAtEnd = false,
        bool keepPriorGrandTotal = false)
    {
        var groupRows = new List<SubtotalInsertionPlan>(groups.Count);
        var pageBreakRows = pageBreakBetweenGroups
            ? new List<uint>(Math.Max(0, groups.Count - 1))
            : [];

        for (var index = groups.Count - 1; index >= 0; index--)
        {
            var group = groups[index];
            groupRows.Add(new SubtotalInsertionPlan(
                group.EndRow + 1,
                $"{group.Label} {caption}",
                group.StartRow,
                group.EndRow));

            if (pageBreakBetweenGroups && index < groups.Count - 1)
            {
                var subsequentInsertions = (uint)index;
                pageBreakRows.Add(group.EndRow + 2 + subsequentInsertions);
            }
        }

        uint grandTotalRow = range.End.Row + (uint)groups.Count + (priorGrandTotalAtEnd ? 0u : 1u);
        var grandTotal = new SubtotalInsertionPlan(
            grandTotalRow,
            $"Grand {caption}",
            range.Start.Row + 1,
            priorGrandTotalAtEnd
                ? groups[^1].EndRow + (uint)groups.Count - 1
                :
            // Excel's Grand Total stops at the last data row: above the final group's own subtotal row,
            // or below it when trailing rows (an empty group-by cell) follow the last group.
            range.End.Row + (uint)groups.Count - (groups.Count > 0 && groups[^1].EndRow == range.End.Row ? 1u : 0u));

        return new SubtotalPlan(groupRows, keepPriorGrandTotal ? null : grandTotal, pageBreakRows);
    }

    private static SubtotalPlan BuildSummaryAbovePlan(
        GridRange range,
        IReadOnlyList<GroupSpan> groups,
        bool pageBreakBetweenGroups,
        string caption)
    {
        var groupRows = new List<SubtotalInsertionPlan>(groups.Count);
        for (var index = groups.Count - 1; index >= 0; index--)
        {
            var group = groups[index];
            groupRows.Add(new SubtotalInsertionPlan(
                group.StartRow,
                $"{group.Label} {caption}",
                group.StartRow + 1,
                group.EndRow + 1));
        }

        uint summaryRow = range.Start.Row + 1;
        uint summaryEndRow = range.End.Row + (uint)groups.Count + 1;
        var grandTotal = new SubtotalInsertionPlan(
            summaryRow,
            $"Grand {caption}",
            // Excel starts the grand total below the first group's own subtotal row.
            summaryRow + 2,
            summaryEndRow);

        var pageBreakRows = pageBreakBetweenGroups
            ? new List<uint>(Math.Max(0, groups.Count - 1))
            : [];
        if (pageBreakBetweenGroups)
        {
            for (var index = 1; index < groups.Count; index++)
                pageBreakRows.Add(groups[index].StartRow + (uint)index + 1);
        }

        return new SubtotalPlan(groupRows, grandTotal, pageBreakRows);
    }

    private static List<GroupSpan> GetGroups(Sheet sheet, GridRange range, uint groupByColumnOffset, bool excelSeparators)
    {
        var groupColumn = range.Start.Col + groupByColumnOffset;
        var groups = new List<GroupSpan>();
        var groupStart = range.Start.Row + 1;

        // Nested Subtotal (Data > Subtotal run a second time over a range that still contains a
        // prior pass's subtotal/grand-total rows, "Replace current subtotals" unchecked) must not
        // treat those leftover rows as ordinary data rows: ApplyInsertAndEdit only wrote the PRIOR
        // pass's group-by column into them, so THIS pass's group-by column is blank there, and a
        // naive scan sees each one as its own distinct one-row group (its "" label differs from the
        // real labels on either side) -- fragmenting a single contiguous group into many spurious
        // extras. Treat every such row as a transparent continuation of whichever real-data group
        // precedes it instead, so this pass's new subtotal lands after the LAST prior subtotal row
        // in the group (matching Excel), not after each one individually. The one exception is the
        // final row of the range: that row is always either the last real data row (first pass) or
        // the previous pass's own grand-total row (a later pass) -- never part of any group -- so it
        // is excluded from the scan entirely; this pass computes its own grand total independently.
        var existingSubtotalRows = new HashSet<uint>(SubtotalRowFinder.Find(sheet, range.Start.Sheet, range));

        // A prior summary-above pass places its Grand Total row (and, transitively, each group's
        // own subtotal row) at the START of the range rather than the end, so the seed row itself
        // -- not just rows scanned by the loop below -- can be one of those leftover subtotal rows.
        // Skip forward past any leading run of existing-subtotal rows before seeding groupStart /
        // currentLabel, so the first genuine data row (not a stale grand-total/subtotal row) anchors
        // the first group, matching how the loop already treats such rows mid-scan.
        while (groupStart <= range.End.Row && existingSubtotalRows.Contains(groupStart))
            groupStart++;

        var scanEnd = range.End.Row > groupStart && existingSubtotalRows.Contains(range.End.Row)
            ? range.End.Row - 1
            : range.End.Row;

        if (!excelSeparators)
        {
            // Summary-above nested passes keep the earlier transparent-continuation behaviour (Excel's
            // layout for that shape has not been measured).
            var legacyLabel = FormatLabel(GetGroupValue(sheet, range, groupStart, groupColumn));
            for (uint row = groupStart + 1; row <= scanEnd; row++)
            {
                if (existingSubtotalRows.Contains(row))
                    continue;

                var label = FormatLabel(GetGroupValue(sheet, range, row, groupColumn));
                if (string.Equals(label, legacyLabel, StringComparison.OrdinalIgnoreCase))
                    continue;

                AddGroup(groups, new GroupSpan(legacyLabel, groupStart, row - 1));
                groupStart = row;
                legacyLabel = label;
            }

            AddGroup(groups, new GroupSpan(legacyLabel, groupStart, scanEnd));
            return groups;
        }

        // Excel (verified via COM) treats every subtotal row left by an earlier pass as a separator: the run
        // of detail rows before it is closed (its new subtotal row lands right above the old one), and
        // detail rows after it start a fresh group even when their label repeats.
        string? currentLabel = FormatLabel(GetGroupValue(sheet, range, groupStart, groupColumn));
        var groupLastDetail = groupStart;

        for (uint row = groupStart + 1; row <= scanEnd; row++)
        {
            if (existingSubtotalRows.Contains(row))
            {
                if (currentLabel is not null)
                    AddGroup(groups, new GroupSpan(currentLabel, groupStart, groupLastDetail));
                currentLabel = null;
                continue;
            }

            var label = FormatLabel(GetGroupValue(sheet, range, row, groupColumn));
            if (currentLabel is null)
            {
                groupStart = row;
                groupLastDetail = row;
                currentLabel = label;
                continue;
            }

            if (string.Equals(label, currentLabel, StringComparison.OrdinalIgnoreCase))
            {
                groupLastDetail = row;
                continue;
            }

            AddGroup(groups, new GroupSpan(currentLabel, groupStart, groupLastDetail));
            groupStart = row;
            groupLastDetail = row;
            currentLabel = label;
        }

        if (currentLabel is not null)
            AddGroup(groups, new GroupSpan(currentLabel, groupStart, groupLastDetail));
        return groups;
    }

    // Excel gives rows with an empty group-by cell no subtotal of their own.
    private static void AddGroup(List<GroupSpan> groups, GroupSpan group)
    {
        if (group.Label.Length > 0)
            groups.Add(group);
    }

    private static ScalarValue GetGroupValue(Sheet sheet, GridRange range, uint row, uint groupColumn)
    {
        var address = new CellAddress(range.Start.Sheet, row, groupColumn);
        if (sheet.GetMergeRegion(address) is { } merge &&
            merge.Start.Sheet == range.Start.Sheet &&
            merge.Start.Col == groupColumn &&
            merge.Start.Row >= range.Start.Row + 1 &&
            merge.Start.Row <= range.End.Row)
        {
            return sheet.GetValue(merge.Start.Row, merge.Start.Col);
        }

        return sheet.GetValue(row, groupColumn);
    }

    private static string FormatLabel(ScalarValue value) => value switch
    {
        TextValue text => text.Value,
        NumberValue number => number.Value.ToString(System.Globalization.CultureInfo.CurrentCulture),
        BoolValue boolean => boolean.Value ? "TRUE" : "FALSE",
        ErrorValue error => error.Code,
        _ => ""
    };

    private readonly record struct GroupSpan(string Label, uint StartRow, uint EndRow);
}
