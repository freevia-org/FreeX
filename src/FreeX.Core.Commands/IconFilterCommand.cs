using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Filters a worksheet or structured-table AutoFilter column by the effective conditional-format icon.</summary>
public sealed class IconFilterCommand : IWorkbookCommand, IRowColumnLayoutCommand
{
    private readonly SheetId _sheetId;
    private readonly GridRange _range;
    private readonly uint _filterColOffset;
    private readonly WorksheetAutoFilterIconFilterModel _filter;
    private FilterUndoSnapshot _undoSnapshot;
    private List<WorksheetAutoFilterColumnModel>? _previousAutoFilterColumns;
    private StructuredTableFilterColumnSnapshot? _tableFilterSnapshot;

    public IconFilterCommand(
        SheetId sheetId,
        GridRange range,
        uint filterColOffset,
        WorksheetAutoFilterIconFilterModel filter)
    {
        _sheetId = sheetId;
        _range = range;
        _filterColOffset = filterColOffset;
        _filter = filter ?? throw new ArgumentNullException(nameof(filter));
    }

    public string Label => "Filter by Cell Icon";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectInvalidFilterRange(_sheetId, _range, _filterColOffset) is { } invalidRange)
            return invalidRange;
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UseAutoFilter) is { } protectedOutcome)
            return protectedOutcome;
        if (string.IsNullOrWhiteSpace(_filter.IconSet) ||
            (_filter.IconId is null && !string.Equals(_filter.IconSet, "NoIcons", StringComparison.OrdinalIgnoreCase)))
            return new CommandOutcome(false, ErrorMessage: "An icon filter requires an icon set and icon id.");

        _undoSnapshot.Reset();
        _undoSnapshot.Capture(sheet);
        var filterCol = _range.Start.Col + _filterColOffset;

        // A column has one active AutoFilter criterion. Relinquish this column's old visibility and
        // remove any value-list ownership before evaluating the new icon criterion.
        FilterHiddenRowUpdater.ClearColumnOwnedRange(sheet, filterCol, _range);
        if (sheet.ActiveValueFilterColumns.Remove(filterCol))
            FilterCommand.RecomputeHiddenRows(sheet, _range);

        var evaluator = new ViewportService();
        var firstDataRow = FilterHiddenRowUpdater.GetFilterableFirstRow(sheet, _range);
        var lastDataRow = StructuredTableEditEffects.GetFilterableLastRow(sheet, _range);
        for (var row = firstDataRow; row <= lastDataRow; row++)
        {
            var address = new CellAddress(_sheetId, row, filterCol);
            var icon = evaluator.GetEffectiveConditionalIcon(ctx.Workbook, address, sheet.GetValue(address));
            var visible = ConditionalFormatIconFilterMatcher.Matches(icon, _filter);
            FilterHiddenRowUpdater.ApplyColumnOwnedVisibility(sheet, filterCol, row, visible);
        }

        var columnModel = new WorksheetAutoFilterColumnModel(
            ColumnId: (int)_filterColOffset,
            Values: [],
            IncludeBlank: false,
            CustomFilters: [],
            CustomFiltersAnd: false,
            CustomFiltersAndRaw: null,
            NativeCustomFiltersAttributes: null,
            Top10: null,
            DynamicFilter: null,
            ColorFilter: null,
            IconFilter: _filter,
            NativeFilterXmls: [])
        {
            DateGroups = [],
            NativeFiltersAttributes = null
        };
        _previousAutoFilterColumns = WorksheetAutoFilterColumnSync.Apply(
            sheet, _range, (int)_filterColOffset, columnModel);

        _tableFilterSnapshot = StructuredTableFilterColumnSync.Apply(
            sheet,
            _range,
            (int)_filterColOffset,
            new StructuredTableFilterColumnModel((int)_filterColOffset, Values: [])
            {
                IconFilter = _filter
            });

        return new CommandOutcome(true, IsNoOp: NothingChanged(sheet));
    }

    private bool NothingChanged(Sheet sheet) =>
        WorksheetAutoFilterColumnSync.Unchanged(sheet, _range, _previousAutoFilterColumns) &&
        StructuredTableFilterColumnSync.Unchanged(sheet, _tableFilterSnapshot) &&
        (!_undoSnapshot.HasSnapshot || _undoSnapshot.Matches(sheet));

    public void Revert(ICommandContext ctx)
    {
        if (!_undoSnapshot.HasSnapshot)
            return;

        var sheet = ctx.GetSheet(_sheetId);
        WorksheetAutoFilterColumnSync.Restore(sheet, _range, _previousAutoFilterColumns);
        StructuredTableFilterColumnSync.Restore(sheet, _tableFilterSnapshot);
        _undoSnapshot.Restore(sheet);
    }
}
