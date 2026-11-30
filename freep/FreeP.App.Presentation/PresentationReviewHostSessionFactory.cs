using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>
/// The delegates the WPF and Avalonia shells supply to build the review workflow session and its pane
/// coordinator. Only the genuine native differences are ports (dirty tracking, title vs status update,
/// the comment-pane render, and the pane visibility projection); the review pane forwarding that both
/// shells used to repeat lives once in <see cref="PresentationReviewHostSessionFactory"/>.
/// </summary>
public sealed record PresentationReviewHostSessionPorts(
    Func<EditingSession> GetEditor,
    Action MarkDirty,
    Action RefreshCanvas,
    Action RefreshNotesPane,
    Action OpenAltTextPane,
    Action OpenHyperlinkDialog,
    Action OpenMediaCaptionPane,
    Action<PresentationCommentPanePlan> RenderCommentPane,
    Action<PresentationAltTextPanePlan> RenderAltTextPaneIfVisible,
    PresentationReadingOrderPaneHostCoordinator ReadingOrderPane,
    Action UpdateAfterCommentMutation,
    Action UpdateAfterCommentNavigation,
    Action UpdateAfterProofingCorrection,
    PresentationCustomDictionaryStore ProofingDictionaryStore,
    PresentationWorkareaPaneSession Panes,
    PresentationMainWindowReviewPaneViewBindings PaneView);

public sealed record PresentationReviewHostSessions(
    PresentationReviewWorkflowSession Workflow,
    PresentationMainWindowReviewPaneCoordinator PaneCoordinator);

/// <summary>
/// Builds the review workflow session and the review pane coordinator that the WPF and Avalonia main
/// windows previously assembled with identical callback forwarding.
/// </summary>
public static class PresentationReviewHostSessionFactory
{
    public static PresentationReviewHostSessions Create(PresentationReviewHostSessionPorts ports)
    {
        ArgumentNullException.ThrowIfNull(ports);
        var readingOrderPane = ports.ReadingOrderPane ?? throw new ArgumentNullException(nameof(ports));

        // The session callbacks and the coordinator reference each other; the callbacks resolve the
        // coordinator lazily, exactly like the hosts' field captures did.
        PresentationMainWindowReviewPaneCoordinator? paneCoordinator = null;
        var workflow = new PresentationReviewWorkflowSession(
            ports.GetEditor,
            new PresentationReviewWorkflowSessionCallbacks(
                MarkDirty: ports.MarkDirty,
                RefreshCanvas: ports.RefreshCanvas,
                RefreshNotesPane: ports.RefreshNotesPane,
                RenderAccessibilityCheckerPaneIfVisible: plan =>
                    paneCoordinator!.RenderAccessibilityPaneIfVisible(plan),
                PresentAccessibilityCheckerPane: plan => paneCoordinator!.PresentAccessibilityPane(plan),
                OpenAltTextPane: ports.OpenAltTextPane,
                OpenHyperlinkDialog: ports.OpenHyperlinkDialog,
                OpenMediaCaptionPane: ports.OpenMediaCaptionPane,
                RenderCommentPane: ports.RenderCommentPane,
                RenderAltTextPaneIfVisible: ports.RenderAltTextPaneIfVisible,
                RenderReadingOrderPaneIfVisible: plan => readingOrderPane.RenderIfVisible(plan),
                PresentReadingOrderPane: plan => readingOrderPane.Present(plan),
                RenderProofingPaneIfVisible: plan => paneCoordinator!.RenderProofingPaneIfVisible(plan),
                PresentProofingPane: plan => paneCoordinator!.PresentProofingPane(plan),
                UpdateAfterCommentMutation: ports.UpdateAfterCommentMutation,
                UpdateAfterCommentNavigation: ports.UpdateAfterCommentNavigation,
                UpdateAfterProofingCorrection: ports.UpdateAfterProofingCorrection),
            ports.ProofingDictionaryStore);
        paneCoordinator = new PresentationMainWindowReviewPaneCoordinator(
            workflow,
            ports.Panes,
            new DelegatingPresentationMainWindowReviewPaneView(ports.PaneView));
        return new PresentationReviewHostSessions(workflow, paneCoordinator);
    }
}
