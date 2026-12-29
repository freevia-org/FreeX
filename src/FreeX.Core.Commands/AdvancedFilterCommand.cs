using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed class AdvancedFilterCommand : IWorkbookCommand, IEstimatesMemory, IRowColumnLayoutCommand
{
    public const uint MaxListRows = 100_000;
    public const uint MaxListColumns = 256;
    public const long MaxListCells = 2_000_000;
    public const uint MaxCriteriaRows = 1_000;
    public const uint MaxCriteriaColumns = 64;
    public const long MaxCriteriaCells = 64_000;
    public const ulong MaxCopyOutputCells = 1_000_000;

    public const string ListRangeTooLargeMessage =
        "Advanced Filter list range is too large. Select a bounded list range with at most 100,000 rows, 256 columns, and 2,000,000 cells.";

    public const string CriteriaRangeTooLargeMessage =
        "Advanced Filter criteria range is too large. Select a bounded criteria range with at most 1,000 rows, 64 columns, and 64,000 cells.";

    public const string CopyOutputTooLargeMessage =
        "Advanced Filter copy output is too large. Select a smaller list range or copy fewer columns.";

    private readonly GridRange _listRange;
    private readonly GridRange _criteriaRange;
    private readonly CellAddress? _copyTo;
    private readonly GridRange? _copyToRange;
    private readonly bool _uniqueRecordsOnly;
    private HashSet<uint>? _previousFilterHiddenRows;
    private List<(CellAddress Address, Cell? OldCell)>? _copySnapshot;
    private TableHeaderRenameTransaction? _headerRename;
    public int EstimatedBytes => (int)Math.Min(int.MaxValue,
        300L * (_copySnapshot?.Count ?? 0) + 8L * (_previousFilterHiddenRows?.Count ?? 0) + (_headerRename?.EstimatedBytes ?? 0));

    public string Label => "Advanced Filter";

    public AdvancedFilterCommand(
        GridRange ListRange,
        GridRange CriteriaRange,
        CellAddress? CopyTo,
        bool UniqueRecordsOnly,
        GridRange? CopyToRange = null)
    {
        _listRange = ListRange;
        _criteriaRange = CriteriaRange;
        _copyTo = CopyTo;
        _copyToRange = CopyToRange;
        _uniqueRecordsOnly = UniqueRecordsOnly;
    }

    /// <summary>Returns the cells a valid copy operation may write or clear.</summary>
    public GridRange? GetCopyDestinationRange(Workbook workbook)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        if (_copyTo is not { } destination ||
            ValidateRangeShape(_listRange, _criteriaRange, _copyTo, _copyToRange) is not null ||
            workbook.GetSheet(_listRange.Start.Sheet) is not { } sheet ||
            workbook.GetSheet(_criteriaRange.Start.Sheet) is not { } criteriaSheet ||
            workbook.GetSheet(destination.Sheet) is not { } destinationSheet ||
            (_copyTo is null && CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UseAutoFilter) is not null))
            return null;

        var headers = AdvancedFilterPlanBuilder.BuildHeaderMap(sheet, _listRange);
        var criteria = AdvancedFilterPlanBuilder.BuildCriteriaRows(criteriaSheet, _criteriaRange, headers, _listRange);
        if (criteria.Error is not null || criteria.Rows.Count == 0)
            return null;

        var outputColumns = ResolveCopyOutputColumns(destinationSheet, headers);
        var matches = AdvancedFilterPlanBuilder.MatchingRows(sheet, _listRange, criteria.Rows, _uniqueRecordsOnly, outputColumns);
        var plan = CreateCopyOutputPlan(destinationSheet, matches.Count, headers);
        if (RejectInvalidCopyOutput(plan) is not null ||
            !WorksheetBounds.TryGetRectangleEnd(destination, plan.RowsToReplace, plan.ClearWidth, out var end))
            return null;

        return new GridRange(destination, end);
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (ValidateRangeShape(_listRange, _criteriaRange, _copyTo, _copyToRange) is { } invalidRange)
            return invalidRange;

        var sheet = ctx.Workbook.GetSheet(_listRange.Start.Sheet);
        if (sheet is null)
            return new CommandOutcome(false, "Advanced Filter list range must belong to this workbook.");

        var criteriaSheet = ctx.Workbook.GetSheet(_criteriaRange.Start.Sheet);
        if (criteriaSheet is null)
            return new CommandOutcome(false, "Advanced Filter criteria range must belong to this workbook.");

        if (_copyTo is null && CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UseAutoFilter) is { } protectedOutcome)
            return protectedOutcome;

        var headers = AdvancedFilterPlanBuilder.BuildHeaderMap(sheet, _listRange);
        var criteria = AdvancedFilterPlanBuilder.BuildCriteriaRows(criteriaSheet, _criteriaRange, headers, _listRange);
        if (criteria.Error is not null)
            return new CommandOutcome(false, criteria.Error);
        if (criteria.Rows.Count == 0)
            return new CommandOutcome(false, "Advanced Filter requires at least one criterion.");

        var destinationSheet = _copyTo is { } destination ? ctx.Workbook.GetSheet(destination.Sheet) : null;
        if (_copyTo is not null && destinationSheet is null)
            return new CommandOutcome(false, "Copy destination sheet must belong to this workbook.");
        // Excel determines uniqueness from the columns being extracted when Copy To
        // names a subset of the list headers.
        var outputColumns = destinationSheet is null ? null : ResolveCopyOutputColumns(destinationSheet, headers);
        var matches = AdvancedFilterPlanBuilder.MatchingRows(sheet, _listRange, criteria.Rows, _uniqueRecordsOnly, outputColumns);

        _previousFilterHiddenRows = null;
        _copySnapshot = null;

        if (_copyTo is null)
        {
            _previousFilterHiddenRows = [.. sheet.FilterHiddenRows];
            var matchedRows = new HashSet<uint>(matches);
            for (var row = _listRange.Start.Row + 1; row <= _listRange.End.Row; row++)
            {
                sheet.FilterHiddenRows.Remove(row);
                if (!matchedRows.Contains(row))
                    sheet.FilterHiddenRows.Add(row);
            }
            return new CommandOutcome(true, IsNoOp: NothingChanged(sheet));
        }

        // The destination was resolved above before evaluating the projected keys.
        if (destinationSheet is null)
            return new CommandOutcome(false, "Copy destination sheet must belong to this workbook.");
        var copyPlan = CreateCopyOutputPlan(destinationSheet, matches.Count, headers);
        if (RejectInvalidCopyOutput(copyPlan) is { } invalidCopyOutput)
            return invalidCopyOutput;
        if (GetLockedCopyDestination(ctx.Workbook, destinationSheet, copyPlan) is { } lockedDestination)
            return lockedDestination;

        var copyEnd = new CellAddress(destinationSheet.Id,
            checked(_copyTo.Value.Row + copyPlan.RowsToReplace - 1),
            checked(_copyTo.Value.Col + copyPlan.ClearWidth - 1));
        _headerRename = TableHeaderRenameTransaction.CaptureRange(ctx, destinationSheet, new GridRange(_copyTo.Value, copyEnd));
        CopyMatches(sheet, destinationSheet, matches, copyPlan);
        // Report both corners of the copy-to range, not just its top-left. Undo/Redo re-select the
        // BOUNDING range of AffectedCells, so a single cell collapsed the restored selection to the
        // destination corner while running the command forward selected the whole copy-to range --
        // undo visibly shrank the selection. Reporting the range the user nominated keeps both
        // directions on the same selection.
        var isNoOp = NothingChanged(destinationSheet);
        if (!isNoOp)
        {
            try { _headerRename.Apply(ctx); }
            catch (InvalidOperationException ex) { Revert(ctx); return new CommandOutcome(false, ex.Message); }
        }
        var headerAffected = _headerRename.Affected;
        return _copyToRange is { } copyToRange
            ? new CommandOutcome(true, AffectedCells: new[] { copyToRange.Start, copyToRange.End }.Concat(headerAffected).Distinct().ToArray(), IsNoOp: isNoOp)
            : new CommandOutcome(true, AffectedCells: new[] { _copyTo.Value }.Concat(headerAffected).Distinct().ToArray(), IsNoOp: isNoOp);
    }

    public static bool IsListRangeWithinSupportedBounds(GridRange range) =>
        range.RowCount <= MaxListRows &&
        range.ColCount <= MaxListColumns &&
        range.CellCount <= MaxListCells;

    public static bool IsCriteriaRangeWithinSupportedBounds(GridRange range) =>
        range.RowCount <= MaxCriteriaRows &&
        range.ColCount <= MaxCriteriaColumns &&
        range.CellCount <= MaxCriteriaCells;

    public static CommandOutcome? ValidateRangeShape(
        GridRange listRange,
        GridRange criteriaRange,
        CellAddress? copyTo,
        GridRange? copyToRange = null)
    {
        if (listRange.Start.Sheet != listRange.End.Sheet ||
            criteriaRange.Start.Sheet != criteriaRange.End.Sheet)
            return new CommandOutcome(false, "Advanced Filter list and criteria ranges must each stay on one sheet.");

        if (!WorksheetBounds.IsValidAddress(listRange.Start) ||
            !WorksheetBounds.IsValidAddress(listRange.End))
            return new CommandOutcome(false, "Advanced Filter list range is outside the worksheet bounds.");

        if (!WorksheetBounds.IsValidAddress(criteriaRange.Start) ||
            !WorksheetBounds.IsValidAddress(criteriaRange.End))
            return new CommandOutcome(false, "Advanced Filter criteria range is outside the worksheet bounds.");

        if (listRange.RowCount < 2)
            return new CommandOutcome(false, "Advanced Filter list range must include headers and at least one data row.");

        if (!IsListRangeWithinSupportedBounds(listRange))
            return new CommandOutcome(false, ListRangeTooLargeMessage);

        if (!IsCriteriaRangeWithinSupportedBounds(criteriaRange))
            return new CommandOutcome(false, CriteriaRangeTooLargeMessage);

        if (copyTo is not { } destination)
            return null;

        if (!WorksheetBounds.IsValidAddress(destination))
            return new CommandOutcome(false, "Advanced Filter copy destination is outside the worksheet bounds.");

        if (copyToRange is not { } range)
            return null;

        if (range.Start.Sheet != destination.Sheet || range.End.Sheet != destination.Sheet)
            return new CommandOutcome(false, "Advanced Filter copy-to range must be on the destination sheet.");

        if (!WorksheetBounds.IsValidAddress(range.Start) ||
            !WorksheetBounds.IsValidAddress(range.End))
            return new CommandOutcome(false, "Advanced Filter copy-to range is outside the worksheet bounds.");

        if (range.Start.Row != range.End.Row)
            return new CommandOutcome(false, "Advanced Filter copy-to range must be one row.");

        if (range.ColCount > MaxListColumns)
            return new CommandOutcome(false, CopyOutputTooLargeMessage);

        return null;
    }

    /// <summary>
    /// r255: Advanced Filter is re-runnable from the ribbon with the dialog's settings unchanged --
    /// the same list range, the same criteria range, the same destination -- and Excel users re-run
    /// it after editing the criteria block, which frequently leaves the same rows matching. Without
    /// this the command still pushed an undo entry, and UndoRedoStack.Push clears the redo stack,
    /// destroying a real edit the user could have redone.
    ///
    /// <para>The decision is POST-HOC and reads the command's own undo record, which is by
    /// construction the complete list of what Apply writes: Revert restores exactly
    /// <c>_previousFilterHiddenRows</c> and <c>_copySnapshot</c> and nothing else. The copy half is
    /// compared cell by cell with the same comparison the cell-editing commands use, so "unchanged"
    /// means every field of every written cell matches what was there -- not merely that the same
    /// addresses were touched.</para>
    /// </summary>
    private bool NothingChanged(Sheet sheet)
    {
        if (_previousFilterHiddenRows is not null
            && !_previousFilterHiddenRows.SetEquals(sheet.FilterHiddenRows))
        {
            return false;
        }

        if (_copySnapshot is not null)
        {
            foreach (var (address, oldCell) in _copySnapshot)
            {
                if (!CellEditCompanionSnapshot.SameCellOrAbsent(sheet, address, oldCell))
                    return false;
            }
        }

        return true;
    }

    public void Revert(ICommandContext ctx)
    {
        _headerRename?.Revert();
        var sheet = ctx.GetSheet(_listRange.Start.Sheet);
        if (_previousFilterHiddenRows is not null)
        {
            sheet.FilterHiddenRows.Clear();
            sheet.FilterHiddenRows.UnionWith(_previousFilterHiddenRows);
        }

        if (_copySnapshot is not null)
        {
            var destinationSheet = ctx.GetSheet(_copyTo!.Value.Sheet);
            foreach (var (address, oldCell) in _copySnapshot)
            {
                if (oldCell is null)
                    destinationSheet.ClearCell(address);
                else
                    destinationSheet.SetCell(address, oldCell.Clone());
            }
        }
    }

    private void CopyMatches(Sheet sheet, Sheet destinationSheet, IReadOnlyList<uint> rows, CopyOutputPlan plan)
    {
        // Capture the source before clearing a destination that overlaps the list.
        Dictionary<(uint Row, uint Col), Cell>? overlappingSource = null;
        if (plan.DestinationOverlapsSource)
        {
            overlappingSource = [];
            for (uint r = 0; r < plan.OutputRowCount; r++)
            for (uint c = 0; c < plan.OutputWidth; c++)
            {
                var sourceRow = r == 0 ? _listRange.Start.Row : rows[(int)r - 1];
                var sourceCol = plan.OutputColumns is null ? _listRange.Start.Col + c : plan.OutputColumns[(int)c];
                var source = new CellAddress(sheet.Id, sourceRow, sourceCol);
                overlappingSource[(r, c)] = CreateExtractedCell(sheet, source);
            }
        }
        _copySnapshot = plan.DestinationOverlapsSource
            ? CreateCopySnapshot(plan.RowsToReplace, plan.ClearWidth)
            : [];

        for (uint r = 0; r < plan.RowsToReplace; r++)
        {
            for (uint c = 0; c < plan.ClearWidth; c++)
            {
                var target = new CellAddress(destinationSheet.Id, _copyTo!.Value.Row + r, _copyTo.Value.Col + c);
                if (plan.DestinationOverlapsSource || r >= plan.OutputRowCount || c >= plan.OutputWidth)
                {
                    SnapshotCopyTarget(destinationSheet, target);
                    destinationSheet.ClearCell(target);
                }
            }
        }

        for (uint r = 0; r < plan.OutputRowCount; r++)
        {
            for (uint c = 0; c < plan.OutputWidth; c++)
            {
                var target = new CellAddress(destinationSheet.Id, _copyTo!.Value.Row + r, _copyTo.Value.Col + c);
                var sourceRow = r == 0 ? _listRange.Start.Row : rows[(int)r - 1];
                var sourceCol = plan.OutputColumns is null ? _listRange.Start.Col + c : plan.OutputColumns[(int)c];
                var source = new CellAddress(sheet.Id, sourceRow, sourceCol);
                var cellToCopy = overlappingSource is null ? CreateExtractedCell(sheet, source) : overlappingSource[(r, c)];
                if (!plan.DestinationOverlapsSource &&
                    destinationSheet.GetCell(target) is { } existingTarget &&
                    CellsHaveSameContent(existingTarget, cellToCopy))
                {
                    continue;
                }

                if (!plan.DestinationOverlapsSource)
                    SnapshotCopyTarget(destinationSheet, target);

                destinationSheet.SetCell(target, cellToCopy);
            }
        }
    }

    private static Cell CreateExtractedCell(Sheet sheet, CellAddress source)
    {
        var cell = sheet.GetCell(source)?.Clone() ?? Cell.FromValue(sheet.GetValue(source));
        if (cell.HasFormula)
        {
            // Advanced Filter's copied results are a snapshot of the calculated
            // values. Retain the source's direct cell formatting.
            var valueCell = Cell.FromValue(sheet.GetValue(source));
            valueCell.StyleId = cell.StyleId;
            valueCell.QuotePrefix = cell.QuotePrefix;
            return valueCell;
        }

        return cell;
    }

    private void SnapshotCopyTarget(Sheet sheet, CellAddress target)
    {
        _copySnapshot!.Add((target, sheet.GetCell(target)?.Clone()));
    }

    private CommandOutcome? GetLockedCopyDestination(Workbook workbook, Sheet sheet, CopyOutputPlan plan)
    {
        if (!sheet.IsProtected)
            return null;

        for (uint r = 0; r < plan.ProtectionCheckRowsToReplace; r++)
        {
            for (uint c = 0; c < plan.ProtectionCheckWidth; c++)
            {
                var target = new CellAddress(sheet.Id, _copyTo!.Value.Row + r, _copyTo.Value.Col + c);
                if (!CommandGuards.CanEditCell(workbook, sheet, target))
                    return CommandGuards.RejectSheetProtected();
            }
        }

        return null;
    }

    private CopyOutputPlan CreateCopyOutputPlan(
        Sheet sheet,
        int outputRows,
        IReadOnlyDictionary<string, uint> headers)
    {
        var outputColumns = ResolveCopyOutputColumns(sheet, headers);
        var outputWidth = outputColumns is null ? _listRange.ColCount : (uint)outputColumns.Count;
        var clearWidth = Math.Max(_listRange.ColCount, outputWidth);
        var rowsToReplace = CountCopyRowsToReplace(sheet, outputRows, clearWidth);
        var outputRowCount = (uint)outputRows + 1;
        var destinationOverlapsSource = CopyDestinationOverlapsListRange(rowsToReplace, clearWidth);
        var protectionCheckWidth = clearWidth;
        var protectionCheckRowsToReplace = rowsToReplace;

        return new CopyOutputPlan(
            outputColumns,
            outputWidth,
            clearWidth,
            rowsToReplace,
            outputRowCount,
            destinationOverlapsSource,
            protectionCheckWidth,
            protectionCheckRowsToReplace);
    }

    private uint CountCopyRowsToReplace(Sheet sheet, int outputRows, uint clearWidth)
    {
        if (_copyTo is null)
            return 0;

        return Math.Max((uint)outputRows + 1, CountExistingDestinationRows(sheet, clearWidth));
    }

    private bool CopyDestinationOverlapsListRange(uint rowsToReplace, uint clearWidth)
    {
        if (_copyTo is null || _copyTo.Value.Sheet != _listRange.Start.Sheet || rowsToReplace == 0 || clearWidth == 0)
            return false;

        var targetStartRow = _copyTo.Value.Row;
        var targetEndRow = (ulong)targetStartRow + rowsToReplace - 1;
        var targetStartCol = _copyTo.Value.Col;
        var targetEndCol = (ulong)targetStartCol + clearWidth - 1;

        return targetStartRow <= _listRange.End.Row &&
               targetEndRow >= _listRange.Start.Row &&
               targetStartCol <= _listRange.End.Col &&
               targetEndCol >= _listRange.Start.Col;
    }

    private static List<(CellAddress Address, Cell? OldCell)> CreateCopySnapshot(uint rowsToReplace, uint clearWidth)
    {
        var targetCount = (ulong)rowsToReplace * clearWidth;
        return targetCount <= int.MaxValue
            ? new List<(CellAddress Address, Cell? OldCell)>((int)targetCount)
            : [];
    }

    private CommandOutcome? RejectInvalidCopyOutput(CopyOutputPlan plan)
    {
        if (_copyTo is not { } destination)
            return null;

        if (!WorksheetBounds.TryGetRectangleEnd(destination, plan.RowsToReplace, plan.ClearWidth, out _))
            return new CommandOutcome(false, "Advanced Filter copy output would exceed the worksheet bounds.");

        if (ExceedsCellBudget(plan.RowsToReplace, plan.ClearWidth, MaxCopyOutputCells) ||
            ExceedsCellBudget(plan.OutputRowCount, plan.OutputWidth, MaxCopyOutputCells))
        {
            return new CommandOutcome(false, CopyOutputTooLargeMessage);
        }

        return null;
    }

    private static bool ExceedsCellBudget(uint rows, uint columns, ulong budget) =>
        columns != 0 && rows > budget / columns;

    private static bool CellsHaveSameContent(Cell left, Cell right)
    {
        return Equals(left.Value, right.Value) &&
               string.Equals(left.FormulaText, right.FormulaText, StringComparison.Ordinal) &&
               left.IgnoreFormulaError == right.IgnoreFormulaError &&
               left.StyleId == right.StyleId &&
               Equals(left.CachedAst, right.CachedAst);
    }

    private uint CountExistingDestinationRows(Sheet sheet, uint outputWidth)
    {
        if (_copyTo is null)
            return 0;

        if (sheet.GetUsedRange() is not { } usedRange || _copyTo.Value.Row > usedRange.End.Row)
            return 0;

        uint count = 0;
        for (var row = _copyTo.Value.Row; row <= usedRange.End.Row; row++)
        {
            var hasOutputCell = false;
            for (uint colOffset = 0; colOffset < outputWidth; colOffset++)
            {
                if (sheet.GetCell(row, _copyTo.Value.Col + colOffset) is null)
                    continue;

                hasOutputCell = true;
                break;
            }

            if (!hasOutputCell)
                break;

            count++;
        }

        return count;
    }

    private IReadOnlyList<uint>? ResolveCopyOutputColumns(Sheet sheet, IReadOnlyDictionary<string, uint> headers)
    {
        if (_copyToRange is not { } range || range.Start.Row != range.End.Row)
            return null;

        var selectedColumns = new List<uint>();
        for (var col = range.Start.Col; col <= range.End.Col; col++)
        {
            var headerText = FilterValueFormatter.ToText(sheet.GetValue(range.Start.Row, col));
            if (string.IsNullOrWhiteSpace(headerText))
                return null;
            if (!headers.TryGetValue(headerText, out var sourceCol))
                return null;

            selectedColumns.Add(sourceCol);
        }

        return selectedColumns.Count == 0 ? null : selectedColumns;
    }

    private readonly record struct CopyOutputPlan(
        IReadOnlyList<uint>? OutputColumns,
        uint OutputWidth,
        uint ClearWidth,
        uint RowsToReplace,
        uint OutputRowCount,
        bool DestinationOverlapsSource,
        uint ProtectionCheckWidth,
        uint ProtectionCheckRowsToReplace);

}
