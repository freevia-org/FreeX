namespace FreeW.Core.Model;

public sealed partial class DocumentCommandBus
{
    /// <summary>Whether this note binding uses an ordered graph rather than legacy paragraph publication.</summary>
    public bool IsOrderedNoteBound => _ownerBinding is NoteBinding binding && binding.IsOrdered;

    /// <summary>Resolves one canonical note run-formatting revision through this binding's owner history.</summary>
    public bool TryResolveNoteFormattingRevision(RevisionEntry entry, bool accept)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!IsNoteBindingCurrent || _ownerBinding is not NoteBinding binding
            || !NoteFormattingRevisionResolutionCommand.Supports(entry)) return false;
        var command = binding.PrepareFormattingRevision(entry, accept);
        if (command is null) return false;
        Execute(command);
        return command.WasResolved;
    }

    /// <summary>Resolves one physically owned note table-row revision through canonical owner history.</summary>
    public bool TryResolveNoteTableRowRevision(RevisionEntry entry, bool accept)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!IsNoteBindingCurrent || _ownerBinding is not NoteBinding binding) return false;
        var command = binding.PrepareTableRowRevision(entry, accept);
        if (command is null) return false;
        Execute(command);
        return command.WasResolved;
    }

    /// <summary>Resolves one supported literal insertion/deletion through its canonical note owner.</summary>
    public bool TryResolveNoteTextRevision(RevisionEntry entry, bool accept)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!IsNoteBindingCurrent || _ownerBinding is not NoteBinding binding
            || !NoteTextRevisionResolutionCommand.Supports(entry)) return false;
        var command = binding.PrepareTextRevision(entry, accept);
        if (command is null) return false;
        Execute(command);
        return command.WasResolved;
    }

    /// <summary>Routes projection commands to the original note's owner history, preserving their context.</summary>
    public static DocumentCommandBus CreateNoteBound(DocumentCommandBus owner,
        TextDocument expectedOwnerDocument, int noteId, bool footnote,
        IDocumentCommandContext projectionContext, Func<bool>? ownerIsCurrent = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(expectedOwnerDocument);
        ArgumentNullException.ThrowIfNull(projectionContext);
        if (owner.HasOwnerBinding || ReferenceEquals(expectedOwnerDocument, projectionContext.Document))
            throw new ArgumentException("A note projection needs a separate document and an unbound owner bus.");
        var binding = new NoteBinding(owner, expectedOwnerDocument, noteId, footnote,
            projectionContext.Document, ownerIsCurrent);
        binding.Validate(owner._context);
        binding.ValidateInitialProjection();
        binding.RefreshProjection();
        var result = new DocumentCommandBus(projectionContext)
        {
            _ownerBinding = binding,
            _ownerBindingAttached = true,
        };
        owner.Changed += result.OnBoundOwnerChanged;
        return result;
    }

    private sealed class NoteBinding : ICommandOwnerBinding
    {
        public DocumentCommandBus Owner { get; }
        private readonly TextDocument _expectedDocument;
        private readonly int _id;
        private readonly bool _footnote;
        private readonly object _expectedNote;
        private readonly Func<bool>? _ownerIsCurrent;
        private Paragraph? _emptyPlaceholder;
        private NoteStoryOwner CanonicalOwner => NoteStoryOwner.Capture(_expectedDocument, _id, _footnote);
        private NoteOrderedStory? Story => _expectedNote is Footnote f ? f.OrderedStory : ((Endnote)_expectedNote).OrderedStory;
        private IReadOnlyList<Block> Roots => Story?.OrderedBlocks ?? Content.Cast<Block>().ToArray();
        public bool IsEmpty => Roots.Count == 0;
        public bool IsOrdered => Story is not null;
        public TextDocument Projection { get; }
        public TextDocument ViewDocument => Projection;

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
        public void ValidateInitialProjection()
        {
            if (Story is null && Projection.Blocks.Any(block => block is not Paragraph))
                throw new InvalidOperationException("A legacy note projection cannot discard unsupported non-paragraph blocks.");
        }
        public void RefreshProjection()
        {
            // Resource definitions belong to the canonical document. Note views carry a derived
            // catalog context, just as their block list is a projection; never adopt it in reverse.
            if (Projection.Styles.Count != _expectedDocument.Styles.Count
                || _expectedDocument.Styles.Any(pair => !Projection.Styles.TryGetValue(pair.Key, out var style)
                    || !NamedStyleCatalogDeltaCommand.SameDefinition(style, pair.Value)))
            {
                Projection.Styles.Clear();
                foreach (var pair in _expectedDocument.Styles)
                    Projection.Styles.Add(pair.Key, NamedStyleCatalogDeltaCommand.CopyDefinition(pair.Value));
            }
            var roots = Roots;
            if (roots.Count == 0)
            {
                _emptyPlaceholder ??= new Paragraph();
                if (Projection.Blocks.Count != 1 || !ReferenceEquals(Projection.Blocks[0], _emptyPlaceholder))
                {
                    Projection.Blocks.Clear(); Projection.Blocks.Add(_emptyPlaceholder);
                }
                return;
            }
            if (Projection.Blocks.Count == roots.Count
                && Projection.Blocks.Zip(roots).All(pair => ReferenceEquals(pair.First, pair.Second))) return;
            Projection.Blocks.EnsureCapacity(roots.Count);
            Projection.Blocks.Clear(); Projection.Blocks.AddRange(roots);
        }
        public void ValidateProjectionOwnership()
        {
            var roots = Roots;
            if (roots.Count == 0)
            {
                if (Projection.Blocks.Count == 0 || Projection.Blocks.Count == 1
                    && ReferenceEquals(Projection.Blocks[0], _emptyPlaceholder)) return;
            }
            else if (Projection.Blocks.Count == roots.Count
                && Projection.Blocks.Zip(roots).All(pair => ReferenceEquals(pair.First, pair.Second))) return;
            throw new InvalidOperationException("The note projection no longer has its canonical paragraph owners.");
        }
        public void RemoveEmptyPlaceholderForReplay()
        {
            if (Roots.Count != 0)
                throw new InvalidOperationException("The original empty note membership has changed.");
            Projection.Blocks.Clear();
        }
        public void PublishProjection(bool restoreEmpty = false)
        {
            if (Story is not null)
            {
                // Ordered commands already publish canonically; neutral formatting keeps root
                // and cell memberships unchanged. Never adopt an unknown mutated projection.
                ValidateProjectionOwnership(); return;
            }
            // Legacy notes retain their original paragraph-only publication behavior.
            if (Projection.Blocks.Any(block => block is not Paragraph))
                throw new InvalidOperationException("A note command produced an unsupported non-paragraph block.");
            var paragraphs = restoreEmpty ? Array.Empty<Paragraph>() : Projection.Blocks.Cast<Paragraph>().ToArray();
            var content = Content;
            content.EnsureCapacity(paragraphs.Length);
            content.Clear(); content.AddRange(paragraphs);
            if (restoreEmpty) RefreshProjection();
        }
        public void CaptureReplayOwnership(DocumentOwnershipCapture capture)
        {
            capture.Add(this, "note", () => [ResolveNote()]);
            CanonicalOwner.CaptureReplayOwnership(capture);
        }
        public void ValidateSupported(IDocumentCommand child)
        {
            if (child is INoteOwnedCommand edit)
            {
                if (!ReferenceEquals(edit.Owner.Document, _expectedDocument) || !ReferenceEquals(edit.Owner.Note, _expectedNote))
                    throw new InvalidOperationException("The prepared edit belongs to another note.");
                return;
            }
            // Row/column creators and arbitrary run/projection callbacks cannot mutate the accepted
            // ordered graph. Admit only the explicitly source-bound topology-neutral pPr command.
            if (Story is not null)
            {
                if (child is not SourceBoundParagraphFormattingCommand)
                    throw new InvalidOperationException("This command has no ordered-note publication adapter.");
                // Formatting is a bounded explicit operation, not a per-keystroke callback. Check
                // its canonical graph against other stories before writing same-node metadata.
                NoteGraphOwnership.Validate(CanonicalOwner, Story.Storage.NoteStructure());
            }
        }
        public NoteFormattingRevisionResolutionCommand? PrepareFormattingRevision(RevisionEntry entry, bool accept)
        {
            var owner = CanonicalOwner;
            // Membership comes from the actual canonical note, never the projection ordinal.
            var belongs = Story is { } story
                ? story.Storage.NoteStructure().Paragraphs.ContainsKey(entry.Paragraph)
                : Content.Any(paragraph => ReferenceEquals(paragraph, entry.Paragraph));
            if (!belongs) return null;
            ValidateProjectionOwnership();
            return NoteFormattingRevisionResolutionCommand.Prepare(owner.ParagraphAddress(entry.Paragraph), entry, accept);
        }
        public NoteTableRowRevisionResolutionCommand? PrepareTableRowRevision(RevisionEntry entry, bool accept)
        {
            // Validate the ORIGINAL projection witness before mapping. A refreshed ordinal must
            // never lend authority to an equal replacement row or another note's table.
            if (entry.Target != RevisionEntryTarget.TableRow || entry.RowWitness is not { } projected
                || Story is not { } story || !RevisionList.IsCurrent(Projection, entry)
                || !story.Storage.NoteStructure().Tables.ContainsKey(projected.Table)) return null;
            ValidateProjectionOwnership();
            var canonical = RevisionList.Enumerate(_expectedDocument).Where(candidate =>
                candidate.Target == RevisionEntryTarget.TableRow && candidate.RowWitness is { } row
                && ReferenceEquals(row.Table, projected.Table) && ReferenceEquals(row.Row, projected.Row)
                && ReferenceEquals(candidate.Paragraph, entry.Paragraph) && candidate.Kind == entry.Kind
                && candidate.Author == entry.Author && candidate.DateXml == entry.DateXml && candidate.Text == entry.Text).ToArray();
            return canonical.Length == 1
                ? NoteTableRowRevisionResolutionCommand.Prepare(CanonicalOwner, canonical[0], accept) : null;
        }
        public NoteTextRevisionResolutionCommand? PrepareTextRevision(RevisionEntry entry, bool accept)
        {
            if (!NoteTextRevisionResolutionCommand.Supports(entry) || !RevisionList.IsCurrent(Projection, entry)) return null;
            var owner = CanonicalOwner;
            var belongs = Story is { } story ? story.Storage.NoteStructure().Paragraphs.ContainsKey(entry.Paragraph)
                : Content.Any(paragraph => ReferenceEquals(paragraph, entry.Paragraph));
            if (!belongs) return null;
            ValidateProjectionOwnership();
            // Projection ordinals and a newly listed equal run are not canonical authority.
            var canonical = RevisionList.Enumerate(_expectedDocument).Where(candidate =>
                candidate.Target == RevisionEntryTarget.Run && ReferenceEquals(candidate.Paragraph, entry.Paragraph)
                && ReferenceEquals(candidate.Run, entry.Run) && candidate.Kind == entry.Kind
                && candidate.Author == entry.Author && candidate.DateXml == entry.DateXml && candidate.Text == entry.Text).ToArray();
            return canonical.Length == 1 ? NoteTextRevisionResolutionCommand.Prepare(
                owner.ParagraphAddress(entry.Paragraph), canonical[0], accept) : null;
        }
        public IDocumentCommand Capture(IDocumentCommand child, IDocumentCommandContext sourceContext)
        {
            ValidateSupported(child);
            return new BoundNoteCommand(this, child, new CapturedContext(child is INoteOwnedCommand ? _expectedDocument : Projection, sourceContext.RevisionAuthor));
        }
    }

    private sealed class BoundNoteCommand(NoteBinding binding, IDocumentCommand child,
        IDocumentCommandContext projectionContext) : IDocumentCommand,
        IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable, IDocumentCommandFailureProof
    {
        private bool _needsRevert;
        private bool _lastFailureLeftSourceUnchanged;
        bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _lastFailureLeftSourceUnchanged;
        private bool PureNoteRevisionRefusal => child is (NoteFormattingRevisionResolutionCommand or NoteTableRowRevisionResolutionCommand or NoteTextRevisionResolutionCommand)
            && child is IDocumentCommandFailureProof { LastFailureLeftSourceUnchanged: true };
        private void ValidateAdmission(IDocumentCommandContext context)
        {
            try { binding.Validate(context); }
            catch { _lastFailureLeftSourceUnchanged = true; throw; }
            _lastFailureLeftSourceUnchanged = false;
        }
        public bool CanRecordReplay => child is IDocumentReplayRecordable { CanRecordReplay: true };
        public void CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
        {
            capture.Context(projectionContext);
            binding.CaptureReplayOwnership(capture);
            ((IDocumentReplayRecordable)child).CaptureReplayOwnership(capture, projectionContext);
            capture.DerivedBlocks(binding.Projection);
        }
        public void ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
        {
            binding.Validate(context); binding.ValidateSupported(child);
            ((IDocumentReplayRecordable)child).ValidateReplayStage(projectionContext, view, apply);
        }
        private bool _wasEmptyBeforeApply;
        private bool _projectionWasEmptyAfterApply;
        public string Label => child.Label;
        public int EstimatedBytes => child.EstimatedBytes;
        public DocumentCommandMutationKind MutationKind => child.MutationKind;
        public bool HasEffect(IDocumentCommandContext context)
        {
            binding.Validate(context); binding.ValidateSupported(child); binding.ValidateProjectionOwnership();
            return child.HasEffect(projectionContext);
        }
        public void ValidateApplyOwnership(IDocumentCommandContext context)
        {
            ValidateAdmission(context); binding.ValidateSupported(child); binding.ValidateProjectionOwnership();
            try
            {
                if (child is IDocumentCommandOwnershipPreflight guarded)
                    guarded.ValidateApplyOwnership(projectionContext);
            }
            catch { _lastFailureLeftSourceUnchanged = PureNoteRevisionRefusal; throw; }
        }
        public void ValidateRevertOwnership(IDocumentCommandContext context)
        {
            ValidateAdmission(context); binding.ValidateSupported(child); binding.ValidateProjectionOwnership();
            try
            {
                if (_needsRevert && child is IDocumentCommandOwnershipPreflight guarded)
                    guarded.ValidateRevertOwnership(projectionContext);
            }
            catch { _lastFailureLeftSourceUnchanged = PureNoteRevisionRefusal; throw; }
        }
        public void ValidateApplyAvailability(IDocumentCommandContext context)
        {
            ValidateAdmission(context); binding.ValidateSupported(child); binding.ValidateProjectionOwnership();
            try
            {
                if (child is IDocumentCommandAvailabilityPreflight guarded)
                    guarded.ValidateApplyAvailability(projectionContext);
            }
            catch { _lastFailureLeftSourceUnchanged = PureNoteRevisionRefusal; throw; }
        }
        public void Apply(IDocumentCommandContext context)
        {
            _lastFailureLeftSourceUnchanged = false;
            ValidateAdmission(context); binding.RefreshProjection();
            ValidateApplyOwnership(context); ValidateApplyAvailability(context);
            ApplyCore(context, false);
        }
        public void ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => ApplyCore(context, true);
        private void ApplyCore(IDocumentCommandContext context, bool preflighted)
        {
            _lastFailureLeftSourceUnchanged = false;
            ValidateAdmission(context); binding.RefreshProjection();
            _wasEmptyBeforeApply = binding.IsEmpty;
            _needsRevert = true;
            try
            {
                if (preflighted && child is IDocumentCommandAvailabilityPreflight guarded)
                    guarded.ApplyAfterAvailabilityPreflight(projectionContext);
                else child.Apply(projectionContext);
                _projectionWasEmptyAfterApply = binding.Projection.Blocks.Count == 0;
                if (child is INoteOwnedCommand) binding.RefreshProjection();
                else binding.PublishProjection();
            }
            catch (Exception failure)
            {
                // This concrete child certifies only its own pre-source guards. It clears that
                // proof before calling the resolver, so an arbitrary execution failure still
                // follows the existing compensation path below.
                if (PureNoteRevisionRefusal)
                {
                    _needsRevert = false; _lastFailureLeftSourceUnchanged = true;
                    throw;
                }
                try
                {
                    child.Revert(projectionContext);
                    if (child is INoteOwnedCommand) binding.RefreshProjection(); else binding.PublishProjection(_wasEmptyBeforeApply);
                    _needsRevert = false;
                }
                catch (Exception rollback) { throw new AggregateException(failure, rollback); }
                throw;
            }
        }
        public void Revert(IDocumentCommandContext context)
        {
            _lastFailureLeftSourceUnchanged = false;
            ValidateAdmission(context); binding.RefreshProjection();
            ValidateRevertOwnership(context);
            if (!_needsRevert) return;
            if (child is not INoteOwnedCommand && _projectionWasEmptyAfterApply) binding.RemoveEmptyPlaceholderForReplay();
            try { child.Revert(projectionContext); }
            catch { _lastFailureLeftSourceUnchanged = PureNoteRevisionRefusal; throw; }
            if (child is INoteOwnedCommand) binding.RefreshProjection(); else binding.PublishProjection(_wasEmptyBeforeApply);
            _needsRevert = false;
        }
    }
}
