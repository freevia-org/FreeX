using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Sets the persisted expanded state of one row-field cache item. The desired state is captured
/// by the command so undo/redo never depends on the state at replay time.
/// </summary>
public sealed class SetPivotFieldItemExpandedCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly string _pivotTableName;
    private readonly int _sourceFieldIndex;
    private readonly int[] _itemIndexes;
    private readonly bool _expanded;
    private PivotFilterStateSnapshot? _snapshot;
    private List<(CellAddress Address, Cell? Cell)>? _targetSnapshot;

    public SetPivotFieldItemExpandedCommand(
        SheetId sheetId,
        string pivotTableName,
        int sourceFieldIndex,
        int itemIndex,
        bool expanded)
        : this(sheetId, pivotTableName, sourceFieldIndex, [itemIndex], expanded)
    {
    }

    public SetPivotFieldItemExpandedCommand(
        SheetId sheetId,
        string pivotTableName,
        int sourceFieldIndex,
        IReadOnlyList<int> itemIndexes,
        bool expanded)
    {
        _sheetId = sheetId;
        _pivotTableName = pivotTableName;
        _sourceFieldIndex = sourceFieldIndex;
        _itemIndexes = itemIndexes.Distinct().Order().ToArray();
        _expanded = expanded;
    }

    public string Label => _expanded ? "Expand PivotTable Item" : "Collapse PivotTable Item";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UsePivotTableReports) is { } protectedOutcome)
            return protectedOutcome;

        if (!CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable))
            return CommandGuards.RejectPivotTableNotFound();

        var rowFieldIndex = pivotTable.RowFields.FindIndex(field => field.SourceFieldIndex == _sourceFieldIndex);
        if (rowFieldIndex < 0)
            return new CommandOutcome(false, "PivotTable row field was not found.");

        var cache = CommandGuards.FindPivotCache(ctx.Workbook, pivotTable);
        if (cache is null || _sourceFieldIndex < 0 || _sourceFieldIndex >= cache.Fields.Count)
            return new CommandOutcome(false, "PivotTable cache field was not found.");

        var cacheField = cache.Fields[_sourceFieldIndex];
        var sharedItems = cacheField.SharedItems;
        var itemCount = sharedItems?.Count ?? cacheField.SharedItemCount ?? 0;
        if (_itemIndexes.Length == 0 || _itemIndexes.Any(index => index < 0 || index >= itemCount))
            return new CommandOutcome(false, "PivotTable item index is outside the cache field.");

        var rowField = pivotTable.RowFields[rowFieldIndex];
        var itemStates = rowField.ItemStates?.ToList() ?? [];
        var priorExpandedByIndex = _itemIndexes.ToDictionary(
            index => index,
            index => itemStates.FirstOrDefault(state => state.ItemIndex == index)?.Expanded ?? true);

        _snapshot = PivotFilterStateSnapshot.Capture(pivotTable);
        _targetSnapshot = AddPivotTableCommand.Snapshot(sheet, pivotTable.LastRenderedRange ?? pivotTable.TargetRange);

        // An omitted d attribute means the item is expanded. Avoid materializing an explicit true
        // when there is no state change; this also keeps re-confirming the current glyph a true no-op.
        if (priorExpandedByIndex.Values.Any(priorExpanded => priorExpanded != _expanded))
        {
            foreach (var itemIndex in _itemIndexes)
            {
                var stateIndex = itemStates.FindIndex(state => state.ItemIndex == itemIndex);
                if (stateIndex >= 0)
                    itemStates[stateIndex] = itemStates[stateIndex] with { Expanded = _expanded };
                else
                    itemStates.Add(new PivotFieldItemState(itemIndex, Expanded: _expanded));
            }

            pivotTable.RowFields[rowFieldIndex] = rowField with { ItemStates = itemStates };
        }

        if (PivotTableCommandRefreshTransaction.RefreshGuarded(
                ctx.Workbook, sheet, pivotTable, _snapshot) is { } failure)
        {
            _snapshot = null;
            _targetSnapshot = null;
            return failure;
        }

        return new CommandOutcome(
            true,
            AffectedCells: [pivotTable.TargetRange.Start],
            IsNoOp: NothingChanged(sheet, pivotTable));
    }

    private bool NothingChanged(Sheet sheet, PivotTableModel pivotTable) =>
        _snapshot is not null
        && _snapshot.Matches(pivotTable)
        && PivotSnapshotComparison.RenderedCellsUnchanged(sheet, _targetSnapshot);

    public void Revert(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable);
        PivotTableCommandRefreshTransaction.Revert(
            ctx.Workbook,
            sheet,
            pivotTable,
            _targetSnapshot,
            _snapshot);
        _snapshot = null;
        _targetSnapshot = null;
    }
}
