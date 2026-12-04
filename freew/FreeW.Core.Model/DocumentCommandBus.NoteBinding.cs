namespace FreeW.Core.Model;

public sealed partial class DocumentCommandBus
{
    private NoteBinding? _noteBinding;
    private bool _noteBindingAttached;

    public bool IsNoteBound => _noteBinding is not null;
    public bool IsNoteBindingCurrent => _noteBindingAttached && _noteBinding?.IsCurrent == true;
    public DocumentCommandBus HistoryAuthority => _noteBinding?.Owner ?? this;

    /// <summary>Routes projection commands to the original note's owner history, preserving their context.</summary>
    public static DocumentCommandBus CreateNoteBound(DocumentCommandBus owner,
        TextDocument expectedOwnerDocument, int noteId, bool footnote,
        IDocumentCommandContext projectionContext, Func<bool>? ownerIsCurrent = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(expectedOwnerDocument);
        ArgumentNullException.ThrowIfNull(projectionContext);
        if (owner.IsNoteBound || ReferenceEquals(expectedOwnerDocument, projectionContext.Document))
            throw new ArgumentException("A note projection needs a separate document and an unbound owner bus.");
        if (projectionContext.Document.Blocks.Any(block => block is not Paragraph))
            throw new InvalidOperationException("A note projection cannot discard unsupported non-paragraph blocks.");
        var binding = new NoteBinding(owner, expectedOwnerDocument, noteId, footnote,
            projectionContext.Document, ownerIsCurrent);
        binding.Validate(owner._context);
        binding.RefreshProjection();
        var result = new DocumentCommandBus(projectionContext)
        {
            _noteBinding = binding,
            _noteBindingAttached = true,
        };
        owner.Changed += result.OnNoteOwnerChanged;
        return result;
    }

    /// <summary>Ends forwarding only. Commands already in owner history retain their original model binding.</summary>
    public void DetachNoteBinding()
    {
        if (_noteBindingAttached && _noteBinding is { } binding)
        {
            binding.Owner.Changed -= OnNoteOwnerChanged;
            _noteBindingAttached = false;
        }
    }

    private void OnNoteOwnerChanged()
    {
        if (!IsNoteBound || !_noteBindingAttached) return;
        if (_noteBinding!.IsCurrent) _noteBinding.RefreshProjection();
        Changed?.Invoke();
    }

    private DocumentCommandBus RequireNoteOwner()
    {
        if (!IsNoteBindingCurrent)
            throw new InvalidOperationException("The original note editing binding is no longer current.");
        return _noteBinding!.Owner;
    }

    private sealed class NoteBinding
    {
        public DocumentCommandBus Owner { get; }
        private readonly TextDocument _expectedDocument;
        private readonly int _id;
        private readonly bool _footnote;
        private readonly object _expectedNote;
        private readonly Func<bool>? _ownerIsCurrent;
        private Paragraph? _emptyPlaceholder;
        public bool IsEmpty => Content.Count == 0;
        public TextDocument Projection { get; }

        public NoteBinding(DocumentCommandBus owner, TextDocument expectedDocument, int id,
            bool footnote, TextDocument projection, Func<bool>? ownerIsCurrent)
        {
            Owner = owner; _expectedDocument = expectedDocument; _id = id; _footnote = footnote;
            Projection = projection; _ownerIsCurrent = ownerIsCurrent;
            _expectedNote = ResolveNote() ?? throw new InvalidOperationException("The note does not exist.");
        }

        private object? ResolveNote() => _footnote
            ? _expectedDocument.Footnotes.GetValueOrDefault(_id)
            : _expectedDocument.Endnotes.GetValueOrDefault(_id);
        private List<Paragraph> Content => _expectedNote switch
        {
            Footnote note => note.Content,
            Endnote note => note.Content,
            _ => throw new InvalidOperationException("Unsupported note owner."),
        };
        public bool IsCurrent => ReferenceEquals(Owner._context.Document, _expectedDocument)
            && (_ownerIsCurrent?.Invoke() ?? true) && ReferenceEquals(ResolveNote(), _expectedNote);
        public void Validate(IDocumentCommandContext context)
        {
            if (!ReferenceEquals(context.Document, _expectedDocument) || !IsCurrent)
                throw new InvalidOperationException("The original document or note owner has been replaced.");
        }
        public void RefreshProjection()
        {
            if (Content.Count == 0)
            {
                _emptyPlaceholder ??= new Paragraph();
                if (Projection.Blocks.Count != 1 || !ReferenceEquals(Projection.Blocks[0], _emptyPlaceholder))
                {
                    Projection.Blocks.Clear(); Projection.Blocks.Add(_emptyPlaceholder);
                }
                return;
            }
            if (Projection.Blocks.Count == Content.Count
                && Projection.Blocks.Zip(Content).All(pair => ReferenceEquals(pair.First, pair.Second))) return;
            Projection.Blocks.Clear(); Projection.Blocks.AddRange(Content);
        }
        public void RemoveEmptyPlaceholderForReplay()
        {
            if (Content.Count != 0)
                throw new InvalidOperationException("The original empty note membership has changed.");
            Projection.Blocks.Clear();
        }
        public void PublishProjection(bool restoreEmpty = false)
        {
            // Notes own paragraphs. Never silently filter a command's unsupported table/other payload.
            if (Projection.Blocks.Any(block => block is not Paragraph))
                throw new InvalidOperationException("A note command produced an unsupported non-paragraph block.");
            Content.Clear();
            if (!restoreEmpty) Content.AddRange(Projection.Blocks.Cast<Paragraph>());
            else RefreshProjection();
        }
        public IDocumentCommand Capture(IDocumentCommand child, IDocumentCommandContext sourceContext) =>
            new BoundNoteCommand(this, child, new CapturedContext(Projection, sourceContext.RevisionAuthor));
    }

    private sealed record CapturedContext(TextDocument Document, string? RevisionAuthor) : IDocumentCommandContext;

    private sealed class BoundNoteCommand(NoteBinding binding, IDocumentCommand child,
        IDocumentCommandContext projectionContext) : IDocumentCommand,
        IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight
    {
        private bool _needsRevert;
        private bool _wasEmptyBeforeApply;
        private bool _projectionWasEmptyAfterApply;
        public string Label => child.Label;
        public int EstimatedBytes => child.EstimatedBytes;
        public DocumentCommandMutationKind MutationKind => child.MutationKind;
        public bool HasEffect(IDocumentCommandContext context)
        {
            binding.Validate(context); binding.RefreshProjection();
            return child.HasEffect(projectionContext);
        }
        public void ValidateApplyOwnership(IDocumentCommandContext context)
        {
            binding.Validate(context); binding.RefreshProjection();
            if (child is IDocumentCommandOwnershipPreflight guarded)
                guarded.ValidateApplyOwnership(projectionContext);
        }
        public void ValidateRevertOwnership(IDocumentCommandContext context)
        {
            binding.Validate(context); binding.RefreshProjection();
            if (_needsRevert && child is IDocumentCommandOwnershipPreflight guarded)
                guarded.ValidateRevertOwnership(projectionContext);
        }
        public void ValidateApplyAvailability(IDocumentCommandContext context)
        {
            binding.Validate(context);
            if (child is IDocumentCommandAvailabilityPreflight guarded)
                guarded.ValidateApplyAvailability(projectionContext);
        }
        public void Apply(IDocumentCommandContext context)
        {
            ValidateApplyOwnership(context); ValidateApplyAvailability(context);
            ApplyCore(context, false);
        }
        public void ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => ApplyCore(context, true);
        private void ApplyCore(IDocumentCommandContext context, bool preflighted)
        {
            binding.Validate(context); binding.RefreshProjection();
            _wasEmptyBeforeApply = binding.IsEmpty;
            _needsRevert = true;
            try
            {
                if (preflighted && child is IDocumentCommandAvailabilityPreflight guarded)
                    guarded.ApplyAfterAvailabilityPreflight(projectionContext);
                else child.Apply(projectionContext);
                _projectionWasEmptyAfterApply = binding.Projection.Blocks.Count == 0;
                binding.PublishProjection();
            }
            catch (Exception failure)
            {
                try
                {
                    child.Revert(projectionContext); binding.PublishProjection(_wasEmptyBeforeApply); _needsRevert = false;
                }
                catch (Exception rollback) { throw new AggregateException(failure, rollback); }
                throw;
            }
        }
        public void Revert(IDocumentCommandContext context)
        {
            ValidateRevertOwnership(context);
            if (!_needsRevert) return;
            if (_projectionWasEmptyAfterApply) binding.RemoveEmptyPlaceholderForReplay();
            child.Revert(projectionContext); binding.PublishProjection(_wasEmptyBeforeApply); _needsRevert = false;
        }
    }
}
