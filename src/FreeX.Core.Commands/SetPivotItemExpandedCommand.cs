using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Changes one PivotTable row item's expanded state as an undoable workbook edit.</summary>
public sealed class SetPivotItemExpandedCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly string _pivotTableName;
    private readonly int _sourceFieldIndex;
    private readonly string _itemValue;
    private readonly bool _isExpanded;
    private IReadOnlyList<string>? _previousCollapsedItems;
    private int _rowFieldIndex = -1;
    private bool _applied;

    public SetPivotItemExpandedCommand(
        SheetId sheetId,
        string pivotTableName,
        int sourceFieldIndex,
        string itemValue,
        bool isExpanded)
    {
        _sheetId = sheetId;
        _pivotTableName = pivotTableName;
        _sourceFieldIndex = sourceFieldIndex;
        _itemValue = itemValue;
        _isExpanded = isExpanded;
    }

    public string Label => _isExpanded ? "Expand Pivot Item" : "Collapse Pivot Item";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(
                sheet, SheetProtectionPermission.UsePivotTableReports) is { } protectedOutcome)
        {
            return protectedOutcome;
        }

        if (!CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable))
            return CommandGuards.RejectPivotTableNotFound();

        _rowFieldIndex = pivotTable.RowFields.FindIndex(field => field.SourceFieldIndex == _sourceFieldIndex);
        if (_rowFieldIndex < 0)
            return new CommandOutcome(false, "PivotTable row field was not found.");

        var field = pivotTable.RowFields[_rowFieldIndex];
        var current = field.CollapsedItems?.ToList() ?? [];
        var isCurrentlyCollapsed = current.Contains(_itemValue, StringComparer.OrdinalIgnoreCase);
        if (_isExpanded == !isCurrentlyCollapsed)
            return new CommandOutcome(true, IsNoOp: true);

        _previousCollapsedItems = field.CollapsedItems?.ToArray();
        if (_isExpanded)
            current.RemoveAll(value => string.Equals(value, _itemValue, StringComparison.OrdinalIgnoreCase));
        else if (!isCurrentlyCollapsed)
            current.Add(_itemValue);

        pivotTable.RowFields[_rowFieldIndex] = field with
        {
            CollapsedItems = current
                .OrderBy(static value => value, StringComparer.OrdinalIgnoreCase)
                .ToArray()
        };
        _applied = true;
        return new CommandOutcome(true, AffectedCells: [pivotTable.TargetRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied)
            return;

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable) &&
            _rowFieldIndex >= 0 && _rowFieldIndex < pivotTable.RowFields.Count &&
            pivotTable.RowFields[_rowFieldIndex].SourceFieldIndex == _sourceFieldIndex)
        {
            pivotTable.RowFields[_rowFieldIndex] = pivotTable.RowFields[_rowFieldIndex] with
            {
                CollapsedItems = _previousCollapsedItems
            };
        }

        _previousCollapsedItems = null;
        _rowFieldIndex = -1;
        _applied = false;
    }
}

/// <summary>Expands every currently collapsed item in one PivotTable row field.</summary>
public sealed class ExpandPivotFieldCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly string _pivotTableName;
    private readonly int _sourceFieldIndex;
    private IReadOnlyList<string>? _previousCollapsedItems;
    private int _rowFieldIndex = -1;
    private bool _applied;

    public ExpandPivotFieldCommand(SheetId sheetId, string pivotTableName, int sourceFieldIndex)
    {
        _sheetId = sheetId;
        _pivotTableName = pivotTableName;
        _sourceFieldIndex = sourceFieldIndex;
    }

    public string Label => "Expand Pivot Field";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(
                sheet, SheetProtectionPermission.UsePivotTableReports) is { } protectedOutcome)
        {
            return protectedOutcome;
        }

        if (!CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable))
            return CommandGuards.RejectPivotTableNotFound();

        _rowFieldIndex = pivotTable.RowFields.FindIndex(field => field.SourceFieldIndex == _sourceFieldIndex);
        if (_rowFieldIndex < 0)
            return new CommandOutcome(false, "PivotTable row field was not found.");

        var field = pivotTable.RowFields[_rowFieldIndex];
        if (field.CollapsedItems is not { Count: > 0 } collapsedItems)
            return new CommandOutcome(true, IsNoOp: true);

        _previousCollapsedItems = collapsedItems.ToArray();
        pivotTable.RowFields[_rowFieldIndex] = field with { CollapsedItems = [] };
        _applied = true;
        return new CommandOutcome(true, AffectedCells: [pivotTable.TargetRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied)
            return;

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable) &&
            _rowFieldIndex >= 0 && _rowFieldIndex < pivotTable.RowFields.Count &&
            pivotTable.RowFields[_rowFieldIndex].SourceFieldIndex == _sourceFieldIndex)
        {
            pivotTable.RowFields[_rowFieldIndex] = pivotTable.RowFields[_rowFieldIndex] with
            {
                CollapsedItems = _previousCollapsedItems
            };
        }

        _previousCollapsedItems = null;
        _rowFieldIndex = -1;
        _applied = false;
    }
}

/// <summary>Collapses every known item in one PivotTable row field.</summary>
public sealed class CollapsePivotFieldCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly string _pivotTableName;
    private readonly int _sourceFieldIndex;
    private readonly IReadOnlyList<string> _itemValues;
    private IReadOnlyList<string>? _previousCollapsedItems;
    private int _rowFieldIndex = -1;
    private bool _applied;

    public CollapsePivotFieldCommand(
        SheetId sheetId,
        string pivotTableName,
        int sourceFieldIndex,
        IReadOnlyList<string> itemValues)
    {
        ArgumentNullException.ThrowIfNull(itemValues);
        _sheetId = sheetId;
        _pivotTableName = pivotTableName;
        _sourceFieldIndex = sourceFieldIndex;
        _itemValues = itemValues
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public string Label => "Collapse Pivot Field";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(
                sheet, SheetProtectionPermission.UsePivotTableReports) is { } protectedOutcome)
        {
            return protectedOutcome;
        }

        if (!CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable))
            return CommandGuards.RejectPivotTableNotFound();

        _rowFieldIndex = pivotTable.RowFields.FindIndex(field => field.SourceFieldIndex == _sourceFieldIndex);
        if (_rowFieldIndex < 0)
            return new CommandOutcome(false, "PivotTable row field was not found.");
        if (_itemValues.Count == 0)
            return new CommandOutcome(false, "PivotTable field items could not be enumerated.");

        var field = pivotTable.RowFields[_rowFieldIndex];
        var current = field.CollapsedItems ?? [];
        if (_itemValues.All(value => current.Contains(value, StringComparer.OrdinalIgnoreCase)))
            return new CommandOutcome(true, IsNoOp: true);

        _previousCollapsedItems = field.CollapsedItems?.ToArray();
        pivotTable.RowFields[_rowFieldIndex] = field with { CollapsedItems = _itemValues };
        _applied = true;
        return new CommandOutcome(true, AffectedCells: [pivotTable.TargetRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied)
            return;

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.TryFindPivotTable(sheet, _pivotTableName, out var pivotTable) &&
            _rowFieldIndex >= 0 && _rowFieldIndex < pivotTable.RowFields.Count &&
            pivotTable.RowFields[_rowFieldIndex].SourceFieldIndex == _sourceFieldIndex)
        {
            pivotTable.RowFields[_rowFieldIndex] = pivotTable.RowFields[_rowFieldIndex] with
            {
                CollapsedItems = _previousCollapsedItems
            };
        }

        _previousCollapsedItems = null;
        _rowFieldIndex = -1;
        _applied = false;
    }
}
