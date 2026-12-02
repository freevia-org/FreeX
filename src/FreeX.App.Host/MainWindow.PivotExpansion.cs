using System.Linq;
using FreeX.App.Presentation.PivotUI;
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
}
