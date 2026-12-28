using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Typing over a pivot report's caption renames it, as in Excel: a value field's name ("Sum of
/// Revenue"), the compact "Row Labels" and "Column Labels" captions, "Grand Total", and a row or
/// column item ("East"). The report is redrawn with the new caption, which is saved as the dataField
/// name, the rowHeaderCaption, colHeaderCaption and grandTotalCaption attributes, and the item's n. Any other cell of the report is refused with
/// Excel's message, so the typed text never sits in a report cell the pivot doesn't know about.
/// </summary>
public sealed class RenamePivotCaptionCommand : IWorkbookCommand
{
    internal const string PartMessage = "We can't change this part of the PivotTable.";
    internal const string BlankNameMessage =
        "Cannot enter a null value as an item or field name in a PivotTable report.";
    internal const string DuplicateNameMessage = "PivotTable field name already exists.";
    // Excel moves the item that already has the typed name to this position; FreeX has no manual
    // item order to keep that in, so it says so instead of renaming a second item to the same name.
    internal const string DuplicateItemMessage =
        "Another item in this field already has that name. FreeX can't move items by typing their name yet.";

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

        var target = Classify(ctx.Workbook, sheet, pivotTable, _cell);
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

        if (target.Kind == CaptionKind.Item &&
            IsTakenItemName(ctx.Workbook, pivotTable, target, name))
        {
            return new CommandOutcome(false, DuplicateItemMessage);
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
            case CaptionKind.Item:
                RenameItem(pivotTable, target, name);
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
        Item,
    }

    internal readonly record struct CaptionTarget(
        CaptionKind Kind,
        int DataFieldIndex = -1,
        bool OnColumns = false,
        int FieldLevel = -1,
        int ItemIndex = -1,
        string ItemLabel = "");

    // Which caption the cell shows, read from where the report draws each one and the text in it.
    internal static CaptionTarget Classify(Workbook workbook, Sheet sheet, PivotTableModel pivotTable, CellAddress cell)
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

        return ClassifyItem(workbook, sheet, pivotTable, cell, text, bodyStart, firstItemRow, startCol);
    }

    // A row item sits in the label columns below the header rows; a column item in the column item
    // rows over the values. The field is the label's level: its indent in compact form, otherwise
    // its column (rows) or row (columns).
    private static CaptionTarget ClassifyItem(
        Workbook workbook,
        Sheet sheet,
        PivotTableModel pivotTable,
        CellAddress cell,
        string text,
        uint bodyStart,
        uint firstItemRow,
        uint startCol)
    {
        var valueStartCol = startCol + (uint)PivotHeaderLayout.LabelColumnCount(pivotTable);
        var onColumns = false;
        int level;
        if (cell.Row >= firstItemRow && cell.Col < valueStartCol && pivotTable.RowFields.Count > 0)
        {
            if (pivotTable.ReportLayout == PivotReportLayout.Compact)
            {
                var indent = sheet.GetCell(cell.Row, cell.Col) is { } labelCell
                    ? workbook.GetStyle(labelCell.StyleId).IndentLevel
                    : 0;
                level = pivotTable.RowFields.Count == 1 ? 0 : indent / Math.Max(1, pivotTable.CompactRowLabelIndent);
            }
            else
            {
                level = (int)(cell.Col - startCol);
            }
        }
        else if (cell.Row < firstItemRow && cell.Col >= valueStartCol && pivotTable.ColumnFields.Count > 0)
        {
            var itemTop = bodyStart + (uint)PivotHeaderLayout.FirstColumnItemRowOffset(pivotTable);
            if (cell.Row < itemTop)
                return default;
            onColumns = true;
            level = (int)(cell.Row - itemTop);
        }
        else
        {
            return default;
        }

        var fields = onColumns ? pivotTable.ColumnFields : pivotTable.RowFields;
        if (level < 0 || level >= fields.Count)
            return default;

        var field = fields[level];
        var label = ItemLabelFor(field, text, workbook, pivotTable);
        var matches = ItemIndexesWithLabel(workbook, pivotTable, field, label);
        return matches.Count == 1
            ? new CaptionTarget(CaptionKind.Item, OnColumns: onColumns, FieldLevel: level, ItemIndex: matches[0], ItemLabel: label)
            : default;
    }

    // The item's own label behind the shown text: a renamed item shows its caption.
    private static string ItemLabelFor(PivotFieldModel field, string text, Workbook workbook, PivotTableModel pivotTable)
    {
        foreach (var state in field.ItemStates ?? [])
        {
            if (string.Equals(state.Caption, text, StringComparison.Ordinal) &&
                PivotTableRefreshService.TryResolveSharedItemDisplayLabel(workbook, pivotTable, field, state.ItemIndex, out var label))
            {
                return label;
            }
        }

        return text;
    }

    private static List<int> ItemIndexesWithLabel(Workbook workbook, PivotTableModel pivotTable, PivotFieldModel field, string label)
    {
        var matches = new List<int>();
        var cache = CommandGuards.FindPivotCache(workbook, pivotTable);
        if (cache is null || field.SourceFieldIndex < 0 || field.SourceFieldIndex >= cache.Fields.Count ||
            cache.Fields[field.SourceFieldIndex].SharedItems is not { } sharedItems)
        {
            return matches;
        }

        for (var index = 0; index < sharedItems.Count; index++)
        {
            if (PivotTableRefreshService.TryResolveSharedItemDisplayLabel(workbook, pivotTable, field, index, out var itemLabel) &&
                string.Equals(itemLabel, label, StringComparison.Ordinal))
            {
                matches.Add(index);
            }
        }

        return matches;
    }

    // Another item of the field already has the name, as its own label or as a caption.
    private static bool IsTakenItemName(Workbook workbook, PivotTableModel pivotTable, CaptionTarget target, string name)
    {
        var field = (target.OnColumns ? pivotTable.ColumnFields : pivotTable.RowFields)[target.FieldLevel];
        var cache = CommandGuards.FindPivotCache(workbook, pivotTable);
        if (cache?.Fields[field.SourceFieldIndex].SharedItems is not { } sharedItems)
            return false;

        for (var index = 0; index < sharedItems.Count; index++)
        {
            if (index == target.ItemIndex ||
                !PivotTableRefreshService.TryResolveSharedItemDisplayLabel(workbook, pivotTable, field, index, out var label))
            {
                continue;
            }

            // A renamed item still owns its own name: taking it would leave two items of that name.
            if (string.Equals(label, name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(PivotTableRefreshService.ItemLabel(workbook, pivotTable, field, label), name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    // Typing the item's own label back drops the caption, as Excel does.
    private static void RenameItem(PivotTableModel pivotTable, CaptionTarget target, string name)
    {
        var fields = target.OnColumns ? pivotTable.ColumnFields : pivotTable.RowFields;
        var field = fields[target.FieldLevel];
        var caption = string.Equals(name, target.ItemLabel, StringComparison.Ordinal) ? null : name;
        var states = field.ItemStates?.ToList() ?? [];
        var stateIndex = states.FindIndex(state => state.ItemIndex == target.ItemIndex);
        if (stateIndex >= 0)
        {
            var updated = states[stateIndex] with { Caption = caption };
            if (updated is { Expanded: null, HideDetails: null, Caption: null })
                states.RemoveAt(stateIndex);
            else
                states[stateIndex] = updated;
        }
        else if (caption is not null)
        {
            states.Add(new PivotFieldItemState(target.ItemIndex, Caption: caption));
        }

        fields[target.FieldLevel] = field with { ItemStates = states.Count == 0 ? null : states };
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
        IReadOnlyList<PivotFieldModel> RowFields,
        IReadOnlyList<PivotFieldModel> ColumnFields,
        IReadOnlyList<PivotDataFieldModel> DataFields,
        string? RowHeaderCaption,
        string? ColumnHeaderCaption,
        string? GrandTotalCaption,
        GridRange? LastRenderedRange) : IPivotTableCommandStateSnapshot
    {
        internal static CaptionSnapshot Capture(PivotTableModel pivotTable) =>
            new(
                pivotTable.RowFields.ToList(),
                pivotTable.ColumnFields.ToList(),
                pivotTable.DataFields.ToList(),
                pivotTable.RowHeaderCaption,
                pivotTable.ColumnHeaderCaption,
                pivotTable.GrandTotalCaption,
                pivotTable.LastRenderedRange);

        public bool Matches(PivotTableModel pivotTable) =>
            PivotSnapshotComparison.SameFields(RowFields, pivotTable.RowFields) &&
            PivotSnapshotComparison.SameFields(ColumnFields, pivotTable.ColumnFields) &&
            PivotSnapshotComparison.SameScalarRecords(DataFields, pivotTable.DataFields) &&
            RowHeaderCaption == pivotTable.RowHeaderCaption &&
            ColumnHeaderCaption == pivotTable.ColumnHeaderCaption &&
            GrandTotalCaption == pivotTable.GrandTotalCaption &&
            LastRenderedRange == pivotTable.LastRenderedRange;

        public void Restore(PivotTableModel pivotTable)
        {
            PivotTableCommandCollections.Replace(pivotTable.RowFields, RowFields);
            PivotTableCommandCollections.Replace(pivotTable.ColumnFields, ColumnFields);
            PivotTableCommandCollections.Replace(pivotTable.DataFields, DataFields);
            pivotTable.RowHeaderCaption = RowHeaderCaption;
            pivotTable.ColumnHeaderCaption = ColumnHeaderCaption;
            pivotTable.GrandTotalCaption = GrandTotalCaption;
            pivotTable.LastRenderedRange = LastRenderedRange;
        }
    }
}
