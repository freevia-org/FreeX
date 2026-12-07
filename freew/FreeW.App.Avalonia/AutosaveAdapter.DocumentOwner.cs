using System.Globalization;
using Avalonia.Controls;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Avalonia;

internal sealed partial class AutosaveAdapter
{
    private Func<OpenDocumentFileSession?>? _getDocumentOwner;
    private Func<AutosaveRecoveryCandidate, bool, Task<DocumentFileExecutionOutcome>>? _recoverDocumentCandidate;

    // Window-owned chooser only: no session, timer, emergency registration, or first-view document.
    public AutosaveAdapter(Func<OpenDocumentFileSession?> getDocumentOwner,
        Func<AutosaveRecoveryCandidate, bool, Task<DocumentFileExecutionOutcome>> recoverCandidate)
    {
        _getDocumentOwner = getDocumentOwner; _recoverDocumentCandidate = recoverCandidate;
    }

    private async Task RecoverDocumentOwnedAsync(Window window, bool manual)
    {
        var expected = _getDocumentOwner?.Invoke();
        if (expected is null || expected.IsDisposed) return;
        var text = FreeWAutosaveProfile.Recovery.ResolveText(UiText.Get);
        try
        {
            var plans = expected.PlanRecoveries();
            if (manual && plans.Count == 0)
            {
                await AvaloniaUserMessageDialog.ShowAsync(window, text.NoDocumentsMessage, text.Title, UserMessageIcon.Information);
                return;
            }
            var explicitDocument = expected.CurrentPath is not null;
            var mode = manual ? AutosaveRecoveryPromptMode.Manual : AutosaveRecoveryPromptMode.StartupQuotedDisplayName;
            await AutosaveRecoveryWorkflow.RunAsync(plans, mode,
                (plan, remaining) => FreeWAutosaveProfile.Recovery.CreateOffer(plan, remaining, mode, UiText.Get),
                async offer =>
                {
                    EnsureCurrent();
                    var accepted = ResolvePromptResponse(offer.Prompt) is { } response ? response
                        : await new DocumentRecoveryPrompt(offer.Prompt).ShowDialog<bool>(window);
                    // A closed/retargeted chooser is cancellation, not an explicit startup decline
                    // that the portable workflow would be entitled to delete from recovery.
                    EnsureCurrent(); return accepted;
                },
                async (plan, useCurrent) =>
                {
                    EnsureCurrent();
                    var execute = _recoverDocumentCandidate ?? throw new OperationCanceledException();
                    var outcome = await execute(plan.Candidate, useCurrent && (manual || !explicitDocument));
                    FreeWAutosaveProfile.Recovery.Complete(plan,
                        accepted: outcome != DocumentFileExecutionOutcome.Canceled,
                        recovered: outcome == DocumentFileExecutionOutcome.Succeeded);
                    if (outcome == DocumentFileExecutionOutcome.Succeeded)
                        expected = _getDocumentOwner?.Invoke(); // Only this operation's accepted adoption may advance its source.
                    return outcome == DocumentFileExecutionOutcome.Succeeded;
                });
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (manual && _getDocumentOwner is not null)
                await AvaloniaUserMessageDialog.ShowErrorAsync(window,
                    string.Format(CultureInfo.CurrentCulture, text.FailureMessageFormat, error.Message), text.Title);
        }
        void EnsureCurrent()
        {
            if (expected is null || expected.IsDisposed || !ReferenceEquals(_getDocumentOwner?.Invoke(), expected))
                throw new OperationCanceledException("The recovery invocation no longer owns this view.");
        }
    }

    private sealed class DocumentRecoveryPrompt : FreeWDialogWindow
    {
        public DocumentRecoveryPrompt(string message)
        {
            var text = FreeWAutosaveProfile.Recovery.ResolveText(UiText.Get);
            AvaloniaRecoveryPromptDialogComposer.Compose(this, message,
                new(text.Title, text.RecoverButton, text.SkipButton), response => Close(response));
        }
    }
}
