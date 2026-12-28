using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Typing over a pivot report's caption renames it, as in Excel: a value field's name ("Sum of
/// Revenue"), the compact "Row Labels" and "Column Labels" captions, and "Grand Total". The report is
/// redrawn with the new caption, which is saved as the dataField name and the rowHeaderCaption,
/// colHeaderCaption and grandTotalCaption attributes. Any other cell of the report is refused with
/// Excel's message, so the typed text never sits in a report cell the pivot doesn't know about.
/// </summary>
public sealed class RenamePivotCaptionCommand : IWorkbookCommand
{
    internal const string PartMessage = "We can't change this part of the PivotTable.";
    internal const string BlankNameMessage =
        "Cannot enter a null value as an item or field name in a PivotTable report.";
    internal const string DuplicateNameMessage = "PivotTable field name already exists.";

    private readonly SheetId _sheetId;
    private readonly CellAddress _cell;
    private readonly string _text;
    private CaptionSnapshot? _snapshot;
    private List<(CellAddress Address, Cell? Cell)>? _targetSnapshot;
    private PivotTableModel? _pivotTable;
    private readonly PivotColumnAutofitUndo _autofit = new();

    public RenamePivotCaptionCommand(SheetId sheetId, CellAddress cell, string text)
    {
        _sheetId = sheetId;
        _cell = cell;
        _text = text;
    }

    public string Label => "Rename PivotTable Caption";

    /// <summary>The pivot whose report covers <paramref name="cell"/>, if any.</summary>
    public static PivotTableModel? FindPivotAt(Sheet sheet, CellAddress cell) =>
        sheet.PivotTables.FirstOrDefault(pivot => CommandGuards.PivotReportRange(pivot).Contains(cell));

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UsePivotTableReports) is { } protectedOutcome)
            return protectedOutcome;

        if (FindPivotAt(sheet, _cell) is not { } pivotTable)
            return new CommandOutcome(false, PartMessage);

        var target = Classify(sheet, pivotTable, _cell);
        if (target.Kind == CaptionKind.None)
            return new CommandOutcome(false, PartMessage);

        var name = _text.Trim();
        if (name.Length == 0)
            return new CommandOutcome(false, BlankNameMessage);

        if (target.Kind == CaptionKind.DataField &&
            IsTakenFieldName(ctx.Workbook, pivotTable, name, target.DataFieldIndex))
        {
            return new CommandOutcome(false, DuplicateNameMessage);
        }

        _pivotTable = pivotTable;
        _snapshot = CaptionSnapshot.Capture(pivotTable);
        _targetSnapshot = AddPivotTableCommand.Snapshot(sheet, CommandGuards.PivotReportRange(pivotTable));

        switch (target.Kind)
        {
            case CaptionKind.DataField:
                pivotTable.DataFields[target.DataFieldIndex] =
                    pivotTable.DataFields[target.DataFieldIndex] with { Name = name };
                break;
            case CaptionKind.RowHeader:
                pivotTable.RowHeaderCaption = name;
                break;
            case CaptionKind.ColumnHeader:
                pivotTable.ColumnHeaderCaption = name;
                break;
            case CaptionKind.GrandTotal:
                pivotTable.GrandTotalCaption = name;
                break;
        }

        if (PivotTableCommandRefreshTransaction.RefreshGuarded(ctx.Workbook, sheet, pivotTable, _snapshot) is { } failure)
        {
            _snapshot = null;
            _targetSnapshot = null;
            return failure;
        }

        _autofit.Apply(ctx.Workbook, sheet, pivotTable);
        return new CommandOutcome(
            true,
            AffectedCells: [_cell],
            IsNoOp: _snapshot.Matches(pivotTable) &&
                PivotSnapshotComparison.RenderedCellsUnchanged(sheet, _targetSnapshot) &&
                _autofit.Unchanged(sheet));
    }

    public void Revert(ICommandContext ctx)
    {
        if (_snapshot is null)
            return;

        var sheet = ctx.GetSheet(_sheetId);
        _autofit.Revert(sheet);
        PivotTableCommandRefreshTransaction.Revert(ctx.Workbook, sheet, _pivotTable, _targetSnapshot, _snapshot);
        _snapshot = null;
        _targetSnapshot = null;
    }

    internal enum CaptionKind
    {
        None,
        DataField,
        RowHeader,
        ColumnHeader,
        GrandTotal,
    }

    internal readonly record struct CaptionTarget(CaptionKind Kind, int DataFieldIndex = -1);

    // Which caption the cell shows, read from where the report draws each one and the text in it.
    internal static CaptionTarget Classify(Sheet sheet, PivotTableModel pivotTable, CellAddress cell)
    {
        if (sheet.GetValue(cell.Row, cell.Col) is not TextValue { Value: var text } ||
            PivotHeaderLayout.IsEmptyReport(pivotTable) ||
            pivotTable.LastRenderedRange is not { } rendered)
        {
            return default;
        }

        var bodyStart = PivotHeaderLayout.BodyStartRow(pivotTable);
        if (cell.Row < bodyStart)
            return default;

        var firstItemRow = bodyStart + (uint)PivotHeaderLayout.HeaderRowCount(pivotTable);
        var startCol = rendered.Start.Col;
        var compact = pivotTable.ReportLayout == PivotReportLayout.Compact;

        if (cell.Row < firstItemRow || (pivotTable.RowFields.Count == 0 && pivotTable.ColumnFields.Count == 0))
        {
            for (var index = 0; index < pivotTable.DataFields.Count; index++)
            {
                if (string.Equals(pivotTable.DataFields[index].Name, text, StringComparison.Ordinal))
                    return new CaptionTarget(CaptionKind.DataField, index);
            }
        }

        if (compact && cell.Row == firstItemRow - 1 && cell.Col == startCol && pivotTable.RowFields.Count > 0 &&
            text == PivotTableRefreshService.RowHeaderCaption(pivotTable))
        {
            return new CaptionTarget(CaptionKind.RowHeader);
        }

        if (compact && cell.Row == bodyStart && pivotTable.ColumnFields.Count > 0 &&
            cell.Col == startCol + (uint)PivotHeaderLayout.LabelColumnCount(pivotTable) &&
            text == PivotTableRefreshService.ColumnHeaderCaption(pivotTable))
        {
            return new CaptionTarget(CaptionKind.ColumnHeader);
        }

        var grandTotal = string.IsNullOrWhiteSpace(pivotTable.GrandTotalCaption) ? "Grand Total" : pivotTable.GrandTotalCaption.Trim();
        if (text == grandTotal &&
            ((cell.Col == startCol && cell.Row == rendered.End.Row) ||
             (cell.Row < firstItemRow && cell.Col == rendered.End.Col)))
        {
            return new CaptionTarget(CaptionKind.GrandTotal);
        }

        return default;
    }

    // Excel refuses a value name that another value or a source field already uses.
    private static bool IsTakenFieldName(Workbook workbook, PivotTableModel pivotTable, string name, int dataFieldIndex)
    {
        for (var index = 0; index < pivotTable.DataFields.Count; index++)
        {
            if (index != dataFieldIndex &&
                string.Equals(pivotTable.DataFields[index].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        var cache = workbook.PivotCaches.FirstOrDefault(candidate => candidate.CacheId == pivotTable.CacheId);
        return cache?.Fields.Any(field => string.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase)) == true;
    }

    private sealed record CaptionSnapshot(
        IReadOnlyList<PivotDataFieldModel> DataFields,
        string? RowHeaderCaption,
        string? ColumnHeaderCaption,
        string? GrandTotalCaption,
        GridRange? LastRenderedRange) : IPivotTableCommandStateSnapshot
    {
        internal static CaptionSnapshot Capture(PivotTableModel pivotTable) =>
            new(
                pivotTable.DataFields.ToList(),
                pivotTable.RowHeaderCaption,
                pivotTable.ColumnHeaderCaption,
                pivotTable.GrandTotalCaption,
                pivotTable.LastRenderedRange);

        public bool Matches(PivotTableModel pivotTable) =>
            PivotSnapshotComparison.SameScalarRecords(DataFields, pivotTable.DataFields) &&
            RowHeaderCaption == pivotTable.RowHeaderCaption &&
            ColumnHeaderCaption == pivotTable.ColumnHeaderCaption &&
            GrandTotalCaption == pivotTable.GrandTotalCaption &&
            LastRenderedRange == pivotTable.LastRenderedRange;

        public void Restore(PivotTableModel pivotTable)
        {
            PivotTableCommandCollections.Replace(pivotTable.DataFields, DataFields);
            pivotTable.RowHeaderCaption = RowHeaderCaption;
            pivotTable.ColumnHeaderCaption = ColumnHeaderCaption;
            pivotTable.GrandTotalCaption = GrandTotalCaption;
            pivotTable.LastRenderedRange = LastRenderedRange;
        }
    }
}
