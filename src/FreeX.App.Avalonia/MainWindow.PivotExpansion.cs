using System.Linq;
using FreeX.App.Presentation.PivotUI;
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
}
