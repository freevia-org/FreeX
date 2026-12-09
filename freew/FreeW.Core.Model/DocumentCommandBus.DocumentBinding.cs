namespace FreeW.Core.Model;

public sealed partial class DocumentCommandBus
{
    private ICommandOwnerBinding? _ownerBinding;
    private bool _ownerBindingAttached;
    private bool HasOwnerBinding => _ownerBinding is not null;
    private bool IsOwnerBindingCurrent => _ownerBindingAttached && _ownerBinding?.IsCurrent == true
        && ReferenceEquals(_context.Document, _ownerBinding.ViewDocument);
    public bool IsNoteBound => _ownerBinding is NoteBinding;
    public bool IsNoteBindingCurrent => IsNoteBound && IsOwnerBindingCurrent;
    public bool IsDocumentBound => _ownerBinding is SharedDocumentBinding;
    public bool IsDocumentBindingCurrent => IsDocumentBound && IsOwnerBindingCurrent;
    public DocumentCommandBus HistoryAuthority => _ownerBinding?.Owner ?? this;

    private interface ICommandOwnerBinding
    {
        DocumentCommandBus Owner { get; }
        TextDocument ViewDocument { get; }
        bool IsCurrent { get; }
        void RefreshProjection();
        IDocumentCommand Capture(IDocumentCommand child, IDocumentCommandContext context);
    }

    /// <summary>Shares the original document's history without giving a stale view a new target.</summary>
    public static DocumentCommandBus CreateDocumentBound(DocumentCommandBus owner,
        TextDocument expectedOwnerDocument, IDocumentCommandContext viewContext, Func<bool>? ownerIsCurrent = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(expectedOwnerDocument);
        ArgumentNullException.ThrowIfNull(viewContext);
        if (owner.HasOwnerBinding || !ReferenceEquals(expectedOwnerDocument, viewContext.Document))
            throw new ArgumentException("A shared view requires the same document and an unbound owner bus.");
        var binding = new SharedDocumentBinding(owner, expectedOwnerDocument, ownerIsCurrent);
        binding.Validate(owner._context);
        var result = new DocumentCommandBus(viewContext) { _ownerBinding = binding, _ownerBindingAttached = true };
        owner.Changed += result.OnBoundOwnerChanged;
        return result;
    }

    /// <summary>Stops view notifications and new commands; accepted history remains with the owner.</summary>
    public void DetachBinding()
    {
        if (_ownerBindingAttached && _ownerBinding is { } binding)
        {
            binding.Owner.Changed -= OnBoundOwnerChanged;
            _ownerBindingAttached = false;
        }
    }

    public void DetachNoteBinding() => DetachBinding();

    private void OnBoundOwnerChanged()
    {
        if (!HasOwnerBinding || !_ownerBindingAttached) return;
        if (_ownerBinding!.IsCurrent) _ownerBinding.RefreshProjection();
        Changed?.Invoke();
    }

    private DocumentCommandBus RequireOwner()
    {
        if (!IsOwnerBindingCurrent)
            throw new InvalidOperationException("The original document editing binding is no longer current.");
        return _ownerBinding!.Owner;
    }

    private sealed record CapturedContext(TextDocument Document, string? RevisionAuthor) : IDocumentCommandContext;

    private sealed class SharedDocumentBinding(DocumentCommandBus owner, TextDocument document,
        Func<bool>? ownerIsCurrent) : ICommandOwnerBinding
    {
        public DocumentCommandBus Owner => owner;
        public TextDocument ViewDocument => document;
        public bool IsCurrent => ReferenceEquals(owner._context.Document, document) && (ownerIsCurrent?.Invoke() ?? true);
        public void Validate(IDocumentCommandContext context)
        {
            if (!ReferenceEquals(context.Document, document) || !IsCurrent)
                throw new InvalidOperationException("The original shared document owner has been replaced.");
        }
        public void RefreshProjection() { } // The two views already reference the same document.
        public IDocumentCommand Capture(IDocumentCommand child, IDocumentCommandContext context) =>
            // This sealed prepared producer never reads context author. Its untracked payload is
            // already complete; a future tracked variant must capture author as data BEFORE its
            // invocation veto, not re-enter that provider during bound submission.
            new BoundDocumentCommand(this, child, new CapturedContext(document,
                child is QuickPartBodyInsertCommand ? null : context.RevisionAuthor));
    }

    private sealed class BoundDocumentCommand(SharedDocumentBinding binding, IDocumentCommand child,
        IDocumentCommandContext viewContext) : IDocumentCommand,
        IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable, IDocumentCommandFailureProof
    {
        private bool _needsRevert;
        private bool _lastFailureLeftSourceUnchanged;
        bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _lastFailureLeftSourceUnchanged;
        private void ValidateAdmission(IDocumentCommandContext context)
        {
            try { binding.Validate(context); }
            catch { _lastFailureLeftSourceUnchanged = true; throw; }
            _lastFailureLeftSourceUnchanged = false;
        }
        private bool PureChildRefusal => ShapeTextCommandAdmission.IsPureRefusal(child)
            || child is PreparedBodyCompositionCommand { PureAdmissionRefusal: true }
            || child is QuickPartBodyInsertCommand { PureAdmissionRefusal: true };
        public bool CanRecordReplay => child is IDocumentReplayRecordable { CanRecordReplay: true };
        public void CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
        {
            capture.Context(viewContext);
            ((IDocumentReplayRecordable)child).CaptureReplayOwnership(capture, viewContext);
        }
        public void ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
        {
            binding.Validate(context);
            ((IDocumentReplayRecordable)child).ValidateReplayStage(viewContext, view, apply);
        }
        public string Label => child.Label;
        public int EstimatedBytes => child.EstimatedBytes;
        public DocumentCommandMutationKind MutationKind => child.MutationKind;
        public bool HasEffect(IDocumentCommandContext context)
        {
            binding.Validate(context);
            return child.HasEffect(viewContext);
        }
        public void ValidateApplyOwnership(IDocumentCommandContext context)
        {
            ValidateAdmission(context);
            try { if (child is IDocumentCommandOwnershipPreflight guarded) guarded.ValidateApplyOwnership(viewContext); }
            catch { _lastFailureLeftSourceUnchanged = PureChildRefusal; throw; }
        }
        public void ValidateRevertOwnership(IDocumentCommandContext context)
        {
            ValidateAdmission(context);
            try { if (_needsRevert && child is IDocumentCommandOwnershipPreflight guarded) guarded.ValidateRevertOwnership(viewContext); }
            catch { _lastFailureLeftSourceUnchanged = PureChildRefusal; throw; }
        }
        public void ValidateApplyAvailability(IDocumentCommandContext context)
        {
            ValidateAdmission(context);
            try
            {
                if (child is IDocumentCommandAvailabilityPreflight guarded) guarded.ValidateApplyAvailability(viewContext);
            }
            catch
            {
                // Only these concrete commands certify an invocation-local pre-write refusal.
                // An arbitrary child exception is never proof of unchanged source.
                _lastFailureLeftSourceUnchanged = PureChildRefusal;
                throw;
            }
        }
        public void Apply(IDocumentCommandContext context)
        {
            _lastFailureLeftSourceUnchanged = false;
            ValidateApplyOwnership(context); ValidateApplyAvailability(context); ApplyCore(context, false);
        }
        public void ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => ApplyCore(context, true);
        private void ApplyCore(IDocumentCommandContext context, bool preflighted)
        {
            _lastFailureLeftSourceUnchanged = false;
            ValidateAdmission(context); _needsRevert = true;
            try
            {
                if (preflighted && child is IDocumentCommandAvailabilityPreflight guarded)
                    guarded.ApplyAfterAvailabilityPreflight(viewContext);
                else child.Apply(viewContext);
            }
            catch (Exception failure)
            {
                if (PureChildRefusal)
                {
                    _lastFailureLeftSourceUnchanged = true; _needsRevert = false;
                    throw; // The child's Apply recheck refused before publishing any source.
                }
                try { child.Revert(viewContext); _needsRevert = false; }
                catch (Exception rollback) { throw new AggregateException(failure, rollback); }
                throw;
            }
        }
        public void Revert(IDocumentCommandContext context)
        {
            _lastFailureLeftSourceUnchanged = false;
            ValidateRevertOwnership(context);
            if (!_needsRevert) return;
            child.Revert(viewContext); _needsRevert = false;
        }
    }
}
