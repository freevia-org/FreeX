using Avalonia.Threading;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // An invocation is ephemeral UI intent, not history or a promise that a later current editor
    // is an alternate write target. Inspector uses the strict source checkpoint; header/footer
    // additionally admits a changed checkpoint only with its own complete bounded target witness.
    internal sealed record ExternalMutationInvocation(
        TextDocument Document, DocumentCommittedStateSnapshot State,
        object BindingIdentity, DocumentView? LegacyOwner,
        OpenDocumentEditingSession? Session, DocumentEditingViewLease? Lease,
        bool IsCanonical, long LegacyGeneration);

    internal ExternalMutationInvocation? CaptureExternalMutationInvocation()
    {
        if (!Dispatcher.UIThread.CheckAccess() || !ReferenceEquals(_doc, CommandSourceDocument)) return null;
        if (_hasOpenDocumentBinding && !TryGetCanonicalExternalMutationTarget(out _, out _)) return null;
        var state = _bus.GetCommittedState();
        if (state.Availability != DocumentCommittedStateAvailability.Available || state.Identity is null) return null;
        return new(_doc, state, _caretBindingIdentity, CommandOwnerEditor, _openDocumentSession,
            _documentViewLease, _hasOpenDocumentBinding, _clipboardModelGeneration);
    }

    internal bool IsExternalMutationInvocationCurrent(ExternalMutationInvocation invocation, bool requireUnchangedSource = true)
    {
        if (!Dispatcher.UIThread.CheckAccess()
            || !ReferenceEquals(invocation.BindingIdentity, _caretBindingIdentity)
            || !ReferenceEquals(invocation.Document, _doc) || !ReferenceEquals(invocation.Document, CommandSourceDocument)
            || !ReferenceEquals(invocation.LegacyOwner, CommandOwnerEditor)
            || invocation.IsCanonical != _hasOpenDocumentBinding
            || !ReferenceEquals(invocation.Session, _openDocumentSession)
            || !ReferenceEquals(invocation.Lease, _documentViewLease)
            || invocation.IsCanonical && _documentViewLease?.IsCurrent != true) return false;
        var state = _bus.GetCommittedState();
        if (state.Availability != DocumentCommittedStateAvailability.Available || state.Identity is null) return false;
        return !requireUnchangedSource || state == invocation.State
            && (invocation.IsCanonical || invocation.LegacyGeneration == _clipboardModelGeneration);
    }
}
