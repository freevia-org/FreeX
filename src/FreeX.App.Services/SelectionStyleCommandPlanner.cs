using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public static class SelectionStyleCommandPlanner
{
    public static IReadOnlyList<GridRange> ResolveRanges(
        GridRange? selectedRange,
        IReadOnlyList<GridRange>? selectedRanges)
    {
        if (selectedRanges is { Count: > 0 })
            return MergeCompleteRectangularBands(selectedRanges);

        return selectedRange is { } range ? [range] : [];
    }

    public static IWorkbookCommand CreateApplyStyleCommand(
        IReadOnlyList<SheetId> targetSheetIds,
        IReadOnlyList<GridRange> ranges,
        StyleDiff diff,
        string title)
    {
        if (targetSheetIds.Count == 0 || ranges.Count == 0)
            return ToCommand(title, []);

        var commands = new List<IWorkbookCommand>(ranges.Count);
        foreach (var range in ranges)
        {
            commands.Add(targetSheetIds.Count > 1
                ? new GroupedApplyStyleCommand(targetSheetIds, range, diff)
                : new ApplyStyleCommand(
                    targetSheetIds[0],
                    StyleSelectionRangePlanner.RemapRangeToSheet(range, targetSheetIds[0]),
                    diff));
        }

        return ToCommand(title, commands);
    }

    /// <summary>
    /// Excel widens a column it has never been told the width of when a new number format makes
    /// a number in it too wide to show (Ctrl+Shift+# on 45000 shows 15-Mar-23, not "####").
    /// Returns the width changes to run after the style change, or none.
    /// </summary>
    public static IReadOnlyList<IWorkbookCommand> CreateNumberFormatColumnWidenCommands(
        Workbook workbook,
        IReadOnlyList<SheetId> targetSheetIds,
        IReadOnlyList<GridRange> ranges,
        StyleDiff diff)
    {
        if (diff.NumberFormat is not { Length: > 0 } format ||
            string.Equals(format, "General", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var commands = new List<IWorkbookCommand>();
        foreach (var sheetId in targetSheetIds)
        {
            if (workbook.GetSheet(sheetId) is not { } sheet)
                continue;

            var widths = new Dictionary<uint, double>();
            foreach (var range in ranges)
            {
                var r = StyleSelectionRangePlanner.RemapRangeToSheet(range, sheetId);
                foreach (var (address, cell) in sheet.EnumerateCells())
                {
                    if (address.Row < r.Start.Row || address.Row > r.End.Row ||
                        address.Col < r.Start.Col || address.Col > r.End.Col ||
                        (sheet.ColumnWidths.ContainsKey(address.Col) && !sheet.EntryWidenedColumns.Contains(address.Col)) ||
                        sheet.HiddenCols.Contains(address.Col) ||
                        cell.Value is not (NumberValue or DateTimeValue))
                    {
                        continue;
                    }

                    var text = NumberFormatter.Format(cell.Value, format);
                    var current = widths.TryGetValue(address.Col, out var w)
                        ? w
                        : sheet.ColumnWidths.GetValueOrDefault(address.Col, sheet.DefaultColumnWidth);
                    var fontSize = workbook.GetStyle(sheet.GetEffectiveStyleId(address.Row, address.Col)).FontSize;
                    if (text is not null &&
                        AutoFitSizingService.EstimateEntryColumnWidth(text, format, fontSize, current) is { } wider)
                    {
                        widths[address.Col] = wider;
                    }
                }
            }

            foreach (var (col, width) in widths)
                commands.Add(new SetColumnWidthCommand(sheetId, col, col, width, entryWidening: true));
        }

        return commands;
    }

    public static IWorkbookCommand CreatePerCellStyleCommand(
        IReadOnlyList<SheetId> targetSheetIds,
        IReadOnlyList<GridRange> ranges,
        Func<GridRange, CellAddress, StyleDiff> createDiff,
        string title,
        Workbook? workbook = null)
    {
        if (targetSheetIds.Count == 0 || ranges.Count == 0)
            return ToCommand(title, []);

        var commands = new List<IWorkbookCommand>();
        foreach (var range in ranges)
            commands.AddRange(CreatePerCellStyleCommands(targetSheetIds, range, createDiff, workbook));

        return ToCommand(title, commands);
    }

    public static IWorkbookCommand CreateRangeCommand(
        IReadOnlyList<SheetId> targetSheetIds,
        IReadOnlyList<GridRange> ranges,
        Func<SheetId, GridRange, IWorkbookCommand> createCommand,
        string title)
    {
        if (targetSheetIds.Count == 0 || ranges.Count == 0)
            return ToCommand(title, []);

        var commands = new List<IWorkbookCommand>(targetSheetIds.Count * ranges.Count);
        foreach (var sheetId in targetSheetIds)
        {
            foreach (var range in ranges)
                commands.Add(createCommand(sheetId, StyleSelectionRangePlanner.RemapRangeToSheet(range, sheetId)));
        }

        return ToCommand(title, commands);
    }

    private static IReadOnlyList<IWorkbookCommand> CreatePerCellStyleCommands(
        IReadOnlyList<SheetId> targetSheetIds,
        GridRange range,
        Func<GridRange, CellAddress, StyleDiff> createDiff,
        Workbook? workbook = null)
    {
        var iterRange = range;
        if (workbook is not null && targetSheetIds.Count > 0)
        {
            var primarySheet = workbook.GetSheet(targetSheetIds[0]);
            if (primarySheet is not null)
                iterRange = ApplyStyleCommand.StyleOnlyCreateZone(primarySheet, range) ?? range;
        }

        return iterRange
            .AllCells()
            .Select(address => (Address: address, Diff: createDiff(range, address)))
            .Where(plan => BorderShortcutService.HasBorderChanges(plan.Diff))
            .Select(plan => CreateCellStyleCommand(targetSheetIds, plan.Address, plan.Diff))
            .ToList();
    }

    private static IWorkbookCommand CreateCellStyleCommand(
        IReadOnlyList<SheetId> targetSheetIds,
        CellAddress sourceAddress,
        StyleDiff diff)
    {
        var sourceRange = new GridRange(sourceAddress, sourceAddress);
        if (targetSheetIds.Count > 1)
            return new GroupedApplyStyleCommand(targetSheetIds, sourceRange, diff);

        var sheetId = targetSheetIds[0];
        var targetAddress = new CellAddress(sheetId, sourceAddress.Row, sourceAddress.Col);
        return new ApplyStyleCommand(sheetId, new GridRange(targetAddress, targetAddress), diff);
    }

    private static IWorkbookCommand ToCommand(string title, IReadOnlyList<IWorkbookCommand> commands) =>
        commands.Count == 1
            ? commands[0]
            : new CompositeWorkbookCommand(title, commands);

    private static IReadOnlyList<GridRange> MergeCompleteRectangularBands(IReadOnlyList<GridRange> ranges)
    {
        if (ranges.Count <= 1)
            return ranges;

        var firstSheet = ranges[0].Start.Sheet;
        if (ranges.Any(range => range.Start.Sheet != firstSheet))
            return ranges;

        var boundingRange = new GridRange(
            new CellAddress(firstSheet, ranges.Min(range => range.Start.Row), ranges.Min(range => range.Start.Col)),
            new CellAddress(firstSheet, ranges.Max(range => range.End.Row), ranges.Max(range => range.End.Col)));

        if (CanMergeRowBands(ranges, boundingRange) ||
            CanMergeColumnBands(ranges, boundingRange))
        {
            return [boundingRange];
        }

        return ranges;
    }

    private static bool CanMergeRowBands(IReadOnlyList<GridRange> ranges, GridRange boundingRange)
    {
        if (ranges.Any(range =>
                range.Start.Col != boundingRange.Start.Col ||
                range.End.Col != boundingRange.End.Col))
        {
            return false;
        }

        var sorted = ranges.OrderBy(range => range.Start.Row).ToList();
        var expectedStartRow = boundingRange.Start.Row;
        for (var i = 0; i < sorted.Count; i++)
        {
            var range = sorted[i];
            if (range.Start.Row != expectedStartRow)
                return false;

            if (range.End.Row == boundingRange.End.Row)
                return i == sorted.Count - 1;

            expectedStartRow = range.End.Row + 1;
        }

        return false;
    }

    private static bool CanMergeColumnBands(IReadOnlyList<GridRange> ranges, GridRange boundingRange)
    {
        if (ranges.Any(range =>
                range.Start.Row != boundingRange.Start.Row ||
                range.End.Row != boundingRange.End.Row))
        {
            return false;
        }

        var sorted = ranges.OrderBy(range => range.Start.Col).ToList();
        var expectedStartCol = boundingRange.Start.Col;
        for (var i = 0; i < sorted.Count; i++)
        {
            var range = sorted[i];
            if (range.Start.Col != expectedStartCol)
                return false;

            if (range.End.Col == boundingRange.End.Col)
                return i == sorted.Count - 1;

            expectedStartCol = range.End.Col + 1;
        }

        return false;
    }
}
