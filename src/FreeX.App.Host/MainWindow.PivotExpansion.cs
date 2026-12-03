using System.Linq;
using FreeX.App.Presentation.PivotUI;
using FreeX.App.Services.Ribbon;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public partial class MainWindow
{
    private void OnPivotRowLabelExpandCollapseRequested(CellAddress address, bool expanded)
    {
        var sheet = _workbook.GetSheet(address.Sheet);
        if (sheet is null)
            return;

        var target = PivotGridAdornmentPlanner
            .BuildRowLabelAdornments(_workbook, sheet)
            .FirstOrDefault(item => item.Cell == address && item.ShowExpandCollapseButton);
        if (string.IsNullOrEmpty(target.PivotTableName) || target.SourceFieldIndex < 0 ||
            target.ItemIndices is not { Count: > 0 } itemIndices)
            return;

        TryExecuteCommand(
            new SetPivotFieldItemExpandedCommand(
                sheet.Id,
                target.PivotTableName,
                target.SourceFieldIndex,
                itemIndices,
                expanded),
            expanded ? "Expand PivotTable Item" : "Collapse PivotTable Item");
    }

    private void OnPivotColumnLabelExpandCollapseRequested(CellAddress address, bool expanded)
    {
        var sheet = _workbook.GetSheet(address.Sheet);
        if (sheet is null)
            return;

        var target = PivotGridAdornmentPlanner
            .BuildColumnLabelAdornments(_workbook, sheet)
            .FirstOrDefault(item => item.Cell == address && item.ShowExpandCollapseButton);
        if (string.IsNullOrEmpty(target.PivotTableName) || target.SourceFieldIndex < 0 ||
            target.ItemIndices is not { Count: > 0 } itemIndices)
            return;

        TryExecuteCommand(
            new SetPivotFieldItemExpandedCommand(
                sheet.Id,
                target.PivotTableName,
                target.SourceFieldIndex,
                itemIndices,
                expanded,
                PivotFieldAxis.Column),
            expanded ? "Expand PivotTable Column Item" : "Collapse PivotTable Column Item");
    }

    private bool TryExecutePivotFieldExpandCollapseAction(WorksheetContextMenuAction action, CellAddress address)
    {
        var expanded = action switch
        {
            WorksheetContextMenuAction.CollapseEntirePivotField => false,
            WorksheetContextMenuAction.ExpandEntirePivotField => true,
            _ => (bool?)null,
        };
        if (expanded is null)
            return false;

        var sheet = _workbook.GetSheet(address.Sheet);
        var target = sheet is null
            ? null
            : PivotGridAdornmentPlanner.FindExpandCollapseTarget(_workbook, sheet, address);
        if (target is not { } fieldTarget ||
            !PivotFieldExpandCollapseCommandFactory.TryCreate(
                _workbook, fieldTarget, expanded.Value, out var command))
        {
            return true;
        }

        TryExecuteCommand(
            command,
            expanded.Value ? "Expand Entire PivotTable Field" : "Collapse Entire PivotTable Field");
        return true;
    }
}
