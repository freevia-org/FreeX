using FreeX.Core.Model;
using System.Buffers;

namespace FreeX.Core.Commands;

public sealed class AverageFilterCommand : IWorkbookCommand, IRowColumnLayoutCommand
{
    private readonly SheetId _sheetId;
    private readonly GridRange _range;
    private readonly uint _filterColOffset;
    private readonly bool _above;
    private FilterUndoSnapshot _undoSnapshot;
    // R33-commands-autofilter-slicer-1: keep the worksheet AutoFilter's <dynamicFilter> filterColumn
    // model in sync with the interactively-applied Above/Below Average criterion, so it round-trips
    // through XlsxWorksheetAutoFilterXmlMapper instead of being silently dropped on save.
    //
    private List<WorksheetAutoFilterColumnModel>? _previousAutoFilterColumns;
    private StructuredTableFilterColumnSnapshot? _previousTableFilterColumns;

    public string Label => _above ? "Above Average Filter" : "Below Average Filter";

    public AverageFilterCommand(SheetId sheetId, GridRange range, uint filterColOffset, bool above)
    {
        _sheetId = sheetId;
        _range = range;
        _filterColOffset = filterColOffset;
        _above = above;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectInvalidFilterRange(_sheetId, _range, _filterColOffset) is { } invalidRange)
            return invalidRange;
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UseAutoFilter) is { } protectedOutcome)
            return protectedOutcome;

        _undoSnapshot.Reset();

        _previousAutoFilterColumns = WorksheetAutoFilterColumnSync.Apply(
            sheet,
            _range,
            (int)_filterColOffset,
            new WorksheetAutoFilterColumnModel(
                ColumnId: (int)_filterColOffset,
                Values: [],
                IncludeBlank: false,
                CustomFilters: [],
                CustomFiltersAnd: false,
                CustomFiltersAndRaw: null,
                NativeCustomFiltersAttributes: null,
                Top10: null,
                DynamicFilter: new WorksheetAutoFilterDynamicFilterModel(Type: _above ? "aboveAverage" : "belowAverage"),
                ColorFilter: null,
                IconFilter: null,
                DateGroups: [],
                NativeFiltersAttributes: null,
                NativeFilterXmls: []));

        _previousTableFilterColumns = StructuredTableFilterColumnSync.Apply(
            sheet,
            _range,
            (int)_filterColOffset,
            new StructuredTableFilterColumnModel(
                (int)_filterColOffset,
                Values: [],
                IncludeBlank: false)
            {
                DynamicFilter = new WorksheetAutoFilterDynamicFilterModel(
                    Type: _above ? "aboveAverage" : "belowAverage")
            });

        var filterCol = _range.Start.Col + _filterColOffset;
        if (sheet.ActiveValueFilterColumns.ContainsKey(filterCol))
        {
            _undoSnapshot.CaptureIfNeeded(sheet);
            FilterHiddenRowUpdater.RemoveValueFilterForReplacement(sheet, filterCol, _range);
        }
        // table-semantics-F1: see FilterHiddenRowUpdater.GetFilterableFirstRow -- a headerless
        // table's first row is itself a data row and must participate in the Above/Below-Average
        // statistic and hiding.
        var firstDataRow = FilterHiddenRowUpdater.GetFilterableFirstRow(sheet, _range);
        // R100-commands-filter-totalsrow-1: see FilterCommand.RecomputeHiddenRows -- exclude a
        // structured table's shown Totals Row from the Above/Below-Average data set and statistic.
        var lastDataRow = StructuredTableEditEffects.GetFilterableLastRow(sheet, _range);
        if (firstDataRow > lastDataRow)
            return new CommandOutcome(true, IsNoOp: NothingChanged(sheet));

        var dataRowCount = (int)Math.Min(lastDataRow - firstDataRow + 1, (uint)int.MaxValue);
        var values = ArrayPool<double>.Shared.Rent(dataRowCount);
        var numericCount = 0;
        var sum = 0d;

        try
        {
            for (var offset = 0; offset < dataRowCount; offset++)
            {
                var row = firstDataRow + (uint)offset;

                // R56-services-autofilter-sort-5-1: a row already hidden by another column's active
                // filter is excluded from Excel's Above/Below-Average statistic (and, via the NaN
                // sentinel below, from the resulting visibility decision for that row too).
                if (FilterHiddenRowUpdater.IsHiddenByAnyOtherActiveMechanism(sheet, filterCol, row))
                {
                    values[offset] = double.NaN;
                    continue;
                }

                if (FilterNumeric.TryGet(sheet.GetValue(row, filterCol), out var number))
                {
                    values[offset] = number;
                    numericCount++;
                    sum += number;
                }
                else
                {
                    values[offset] = double.NaN;
                }
            }

            if (numericCount == 0)
            {
                if (!sheet.ColumnFilterOwnedRows.TryGetValue(filterCol, out var ownedRows) || ownedRows.Count == 0)
                    return new CommandOutcome(true, IsNoOp: NothingChanged(sheet));

                _undoSnapshot.CaptureIfNeeded(sheet);
                FilterHiddenRowUpdater.ClearColumnOwnedRange(sheet, filterCol, _range);
                return new CommandOutcome(true, IsNoOp: NothingChanged(sheet));
            }

            var average = sum / numericCount;

            for (var offset = 0; offset < dataRowCount; offset++)
            {
                var value = values[offset];
                var visible = !double.IsNaN(value) && (_above ? value > average : value < average);
                var row = firstDataRow + (uint)offset;
                if (FilterHiddenRowUpdater.IsColumnOwnedVisibilityAlreadyCorrect(sheet, filterCol, row, visible))
                    continue;

                _undoSnapshot.CaptureIfNeeded(sheet);
                FilterHiddenRowUpdater.ApplyColumnOwnedVisibility(sheet, filterCol, row, visible);
            }
        }
        finally
        {
            ArrayPool<double>.Shared.Return(values);
        }

        return new CommandOutcome(true, IsNoOp: NothingChanged(sheet));
    }


    /// <summary>
    /// r253: Above/Below-Average filtering is re-applicable -- the Filter menu leaves the criterion
    /// checked, and re-running it (or running it on a column whose rows already satisfy it) writes
    /// exactly what is already there. Without this the command still pushed an undo entry, and
    /// UndoRedoStack.Push clears the redo stack, destroying a real edit the user could have redone.
    ///
    /// <para>The decision is POST-HOC and reads the command's own undo record, which is by
    /// construction the complete list of what Apply writes: Revert restores both AutoFilter
    /// snapshots and <c>_undoSnapshot</c>, so if none differs from the
    /// sheet, nothing was written. Nothing here mirrors the edit, so nothing here can drift from
    /// it.</para>
    /// </summary>
    private bool NothingChanged(Sheet? sheet) =>
        sheet is not null
        && WorksheetAutoFilterColumnSync.Unchanged(sheet, _range, _previousAutoFilterColumns)
        && StructuredTableFilterColumnSync.Unchanged(sheet, _previousTableFilterColumns)
        && (!_undoSnapshot.HasSnapshot || _undoSnapshot.Matches(sheet));

    public void Revert(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        WorksheetAutoFilterColumnSync.Restore(sheet, _range, _previousAutoFilterColumns);
        StructuredTableFilterColumnSync.Restore(sheet, _previousTableFilterColumns);

        if (!_undoSnapshot.HasSnapshot)
            return;

        _undoSnapshot.Restore(sheet);
    }
}
