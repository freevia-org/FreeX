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
        ArgumentNullException.ThrowIfNull(getDocumentOwner);
        ArgumentNullException.ThrowIfNull(recoverCandidate);
        _getDocumentOwner = getDocumentOwner; _recoverDocumentCandidate = recoverCandidate;
    }

    private Task<bool> RecoverDocumentOwnedAsync(Window window, bool manual)
    {
        var expected = _getDocumentOwner?.Invoke();
        if (expected is null || expected.IsDisposed) return Task.FromResult(false);
        var source = expected;
        return AvaloniaAutosaveRecoveryHost.RecoverOwnedAsync(window, FreeWAutosaveProfile.Recovery,
            source.PlanRecoveries, () => expected?.CurrentPath is not null, Current,
            async (plan, useCurrent) =>
            {
                if (!Current() || _recoverDocumentCandidate is not { } execute)
                    return AutosaveRecoveryOperationOutcome.Canceled;
                // This native operation already owns the real file-session dirty/adoption gate.
                var outcome = await execute(plan.Candidate, useCurrent);
                if (useCurrent && outcome == DocumentFileExecutionOutcome.Succeeded)
                    expected = _getDocumentOwner?.Invoke();
                return outcome switch
                {
                    DocumentFileExecutionOutcome.Succeeded => AutosaveRecoveryOperationOutcome.Succeeded,
                    DocumentFileExecutionOutcome.Canceled => AutosaveRecoveryOperationOutcome.Canceled,
                    _ => AutosaveRecoveryOperationOutcome.Failed,
                };
            }, manual, UiText.Get, ResolvePromptResponse);
        bool Current() => expected is not null && !expected.IsDisposed
            && ReferenceEquals(_getDocumentOwner?.Invoke(), expected);
    }
}
