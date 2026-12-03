using System.Linq;
using FreeX.App.Presentation.PivotUI;
using FreeX.App.Services.Ribbon;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private void OnPivotRowLabelExpansionRequested(
        object? sender,
        PivotRowLabelExpansionRequestedEventArgs request)
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit() ||
            request.Cell.Sheet != _session.ActiveSheet.Id)
            return;

        string? pivotTableName;
        int sourceFieldIndex;
        IReadOnlyList<int>? itemIndices;
        if (request.Axis == PivotFieldAxis.Column)
        {
            var target = PivotGridAdornmentPlanner
                .BuildColumnLabelAdornments(_session.Workbook, _session.ActiveSheet)
                .FirstOrDefault(item => item.Cell == request.Cell && item.ShowExpandCollapseButton);
            pivotTableName = target.PivotTableName;
            sourceFieldIndex = target.SourceFieldIndex;
            itemIndices = target.ItemIndices;
        }
        else
        {
            var target = PivotGridAdornmentPlanner
                .BuildRowLabelAdornments(_session.Workbook, _session.ActiveSheet)
                .FirstOrDefault(item => item.Cell == request.Cell && item.ShowExpandCollapseButton);
            pivotTableName = target.PivotTableName;
            sourceFieldIndex = target.SourceFieldIndex;
            itemIndices = target.ItemIndices;
        }

        if (string.IsNullOrEmpty(pivotTableName) || sourceFieldIndex < 0 || itemIndices is not { Count: > 0 })
            return;

        var result = _session.ExecuteReviewCommand(new SetPivotFieldItemExpandedCommand(
            request.Cell.Sheet,
            pivotTableName,
            sourceFieldIndex,
            itemIndices,
            request.Expanded,
            request.Axis));
        if (!result.Success)
        {
            ShowEditIssue(result.ErrorMessage ?? "The PivotTable item could not be expanded or collapsed.");
            return;
        }

        if (!result.IsNoOp)
            RefreshShell(request.Axis == PivotFieldAxis.Column
                ? request.Expanded ? "PivotTable column item expanded." : "PivotTable column item collapsed."
                : request.Expanded ? "PivotTable item expanded." : "PivotTable item collapsed.");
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

        if (_isOpening || _isSaving || address.Sheet != _session.ActiveSheet.Id ||
            !TryCommitPendingFormulaEdit())
        {
            return true;
        }

        var target = PivotGridAdornmentPlanner.FindExpandCollapseTarget(
            _session.Workbook, _session.ActiveSheet, address);
        if (target is not { } fieldTarget ||
            !PivotFieldExpandCollapseCommandFactory.TryCreate(
                _session.Workbook, fieldTarget, expanded.Value, out var command))
        {
            return true;
        }

        var result = _session.ExecuteReviewCommand(command);
        if (!result.Success)
        {
            ShowEditIssue(result.ErrorMessage ?? "The PivotTable field could not be expanded or collapsed.");
            return true;
        }

        if (!result.IsNoOp)
            RefreshShell(expanded.Value ? "PivotTable field expanded." : "PivotTable field collapsed.");
        return true;
    }
}
