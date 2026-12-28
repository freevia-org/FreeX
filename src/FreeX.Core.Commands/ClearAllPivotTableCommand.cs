using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// PivotTable Analyze &gt; Clear &gt; Clear All: takes every field off the report (rows, columns,
/// filters and values) together with its filters and sorts, and leaves the empty report in place, as
/// Excel's <c>PivotTable.ClearTable</c> does. The column widths stay as they were.
/// </summary>
public sealed class ClearAllPivotTableCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly string _pivotTableName;
    private PivotClearAllStateSnapshot? _snapshot;
    private List<(CellAddress Address, Cell? Cell)>? _targetSnapshot;
    private List<GridRange>? _oldMergedRegions;

    public ClearAllPivotTableCommand(SheetId sheetId, string pivotTableName)
    {
        _sheetId = sheetId;
        _pivotTableName = pivotTableName;
    }

    public string Label => "Clear All";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UsePivotTableReports) is { } protectedOutcome)
            return protectedOutcome;

        if (!CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable))
            return CommandGuards.RejectPivotTableNotFound();

        if (PivotClearAllStateSnapshot.IsEmpty(pivotTable))
            return new CommandOutcome(true, AffectedCells: [pivotTable.TargetRange.Start], IsNoOp: true);

        var footprint = pivotTable.LastRenderedRange ?? pivotTable.TargetRange;
        _snapshot = PivotClearAllStateSnapshot.Capture(pivotTable);
        _targetSnapshot = AddPivotTableCommand.Snapshot(sheet, footprint);
        _oldMergedRegions = sheet.MergedRegions.Where(region => region.Overlaps(footprint)).ToList();

        PivotTableRefreshService.ClearRenderedRange(sheet, footprint);
        // Excel keeps the empty report where the report body was, below the Filters area it removes.
        var target = pivotTable.TargetRange;
        var bodyStart = new CellAddress(target.Start.Sheet, PivotHeaderLayout.BodyStartRow(pivotTable), target.Start.Col);
        pivotTable.TargetRange = new GridRange(
            bodyStart,
            new CellAddress(target.End.Sheet, Math.Max(target.End.Row, bodyStart.Row), target.End.Col));
        pivotTable.RowFields.Clear();
        pivotTable.ColumnFields.Clear();
        pivotTable.PageFields.Clear();
        pivotTable.DataFields.Clear();
        pivotTable.LabelFilters.Clear();
        pivotTable.ValueFilters.Clear();
        pivotTable.Sorts.Clear();
        pivotTable.LastRenderedRange = null;
        // Excel's empty report: the header row is its first row, with no data columns yet.
        pivotTable.FirstHeaderRow = 1;
        pivotTable.FirstDataRow = 1;
        pivotTable.FirstDataColumn = 0;
        PivotTableRefreshService.UpdateBoundPivotCharts(ctx.Workbook, sheet, pivotTable);

        return new CommandOutcome(true, AffectedCells: [pivotTable.TargetRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_snapshot is null)
            return;

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable))
            _snapshot.Restore(pivotTable);

        AddPivotTableCommand.Restore(sheet, _targetSnapshot);
        if (_oldMergedRegions is { Count: > 0 })
        {
            foreach (var region in _oldMergedRegions)
                sheet.AddMergedRegion(region);
        }

        if (pivotTable is not null)
            PivotTableRefreshService.UpdateBoundPivotCharts(ctx.Workbook, sheet, pivotTable);
        _snapshot = null;
        _targetSnapshot = null;
        _oldMergedRegions = null;
    }
}

internal sealed record PivotClearAllStateSnapshot(
    IReadOnlyList<PivotFieldModel> RowFields,
    IReadOnlyList<PivotFieldModel> ColumnFields,
    IReadOnlyList<PivotFieldModel> PageFields,
    IReadOnlyList<PivotDataFieldModel> DataFields,
    IReadOnlyList<PivotLabelFilterModel> LabelFilters,
    IReadOnlyList<PivotValueFilterModel> ValueFilters,
    IReadOnlyList<PivotSortModel> Sorts,
    GridRange? LastRenderedRange,
    GridRange TargetRange,
    int FirstHeaderRow,
    int FirstDataRow,
    int FirstDataColumn)
{
    internal static bool IsEmpty(PivotTableModel pivotTable) =>
        pivotTable.RowFields.Count == 0 &&
        pivotTable.ColumnFields.Count == 0 &&
        pivotTable.PageFields.Count == 0 &&
        pivotTable.DataFields.Count == 0 &&
        pivotTable.LabelFilters.Count == 0 &&
        pivotTable.ValueFilters.Count == 0 &&
        pivotTable.Sorts.Count == 0;

    internal static PivotClearAllStateSnapshot Capture(PivotTableModel pivotTable) =>
        new(
            pivotTable.RowFields.ToList(),
            pivotTable.ColumnFields.ToList(),
            pivotTable.PageFields.ToList(),
            pivotTable.DataFields.ToList(),
            pivotTable.LabelFilters.ToList(),
            pivotTable.ValueFilters.ToList(),
            pivotTable.Sorts.ToList(),
            pivotTable.LastRenderedRange,
            pivotTable.TargetRange,
            pivotTable.FirstHeaderRow,
            pivotTable.FirstDataRow,
            pivotTable.FirstDataColumn);

    internal void Restore(PivotTableModel pivotTable)
    {
        PivotTableCommandCollections.Replace(pivotTable.RowFields, RowFields);
        PivotTableCommandCollections.Replace(pivotTable.ColumnFields, ColumnFields);
        PivotTableCommandCollections.Replace(pivotTable.PageFields, PageFields);
        PivotTableCommandCollections.Replace(pivotTable.DataFields, DataFields);
        PivotTableCommandCollections.Replace(pivotTable.LabelFilters, LabelFilters);
        PivotTableCommandCollections.Replace(pivotTable.ValueFilters, ValueFilters);
        PivotTableCommandCollections.Replace(pivotTable.Sorts, Sorts);
        pivotTable.LastRenderedRange = LastRenderedRange;
        pivotTable.TargetRange = TargetRange;
        pivotTable.FirstHeaderRow = FirstHeaderRow;
        pivotTable.FirstDataRow = FirstDataRow;
        pivotTable.FirstDataColumn = FirstDataColumn;
    }
}
