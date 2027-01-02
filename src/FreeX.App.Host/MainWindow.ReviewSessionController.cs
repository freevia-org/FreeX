using FreeX.App.Presentation.Comments;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public partial class MainWindow
{
    private PresentationReviewSessionController ReviewSessionController =>
        new(new PresentationReviewSessionAdapter(
            () => _workbook,
            () => _currentSheetId,
            // Notes and comments go on the active cell, as in Excel, not the selection's corner.
            () => ReviewTargetCellPlanner.Resolve(SheetGrid.SelectedRange, SheetGrid.ActiveCell),
            () => AppOptions.NormalizeUserName(_options.UserName),
            (plan, fallbackRange) =>
            {
                if (!TryExecuteRepeatableCurrentRangeCommand(
                        plan.Label,
                        fallbackRange,
                        range => plan.CreateCommand(ReviewTargetCellPlanner.Resolve(range, SheetGrid.ActiveCell)),
                        out var outcome))
                {
                    return new PresentationCommentMutationExecutionResult(
                        false,
                        LocalizeCommandErrorMessage(outcome.ErrorMessage),
                        outcome.IsNoOp);
                }

                return new PresentationCommentMutationExecutionResult(true, null, outcome.IsNoOp);
            },
            SetActiveCell));

    private void ApplyReviewRefreshPlan(PresentationReviewRefreshPlan plan)
    {
        if (plan.RefreshViewport)
            UpdateViewport();
        if (plan.RefreshCommandStates)
            RefreshReviewCommentNoteCommandStates();
        if (plan.RefreshCommentPanes)
            RefreshOpenReviewCommentNoteWindows();
    }
}
