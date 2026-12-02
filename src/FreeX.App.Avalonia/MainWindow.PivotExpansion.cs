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

        var target = PivotGridAdornmentPlanner
            .BuildRowLabelAdornments(_session.Workbook, _session.ActiveSheet)
            .FirstOrDefault(item => item.Cell == request.Cell && item.ShowExpandCollapseButton);
        if (string.IsNullOrEmpty(target.PivotTableName) || target.SourceFieldIndex < 0 ||
            target.ItemIndices is not { Count: > 0 } itemIndices)
            return;

        var result = _session.ExecuteReviewCommand(new SetPivotFieldItemExpandedCommand(
            request.Cell.Sheet,
            target.PivotTableName,
            target.SourceFieldIndex,
            itemIndices,
            request.Expanded));
        if (!result.Success)
        {
            ShowEditIssue(result.ErrorMessage ?? "The PivotTable item could not be expanded or collapsed.");
            return;
        }

        if (!result.IsNoOp)
            RefreshShell(request.Expanded ? "PivotTable item expanded." : "PivotTable item collapsed.");
    }
}
