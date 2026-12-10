namespace FreeW.Core.Model;

// Constructor data, never a renderer callback. Accepted replay keeps the original cohort.
internal enum ShapeCharacterFormattingCapability { Body, HeaderFooterUntrackedClear, HeaderFooterFont }

/// <summary>One accepted source-bound textbox paragraph edit. No caller/renderer callback is retained or rerun.</summary>
public sealed class EditShapeTextParagraphCommand : IDocumentCommand, IDocumentCommandOwnershipPreflight,
    IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable, IDocumentCommandFailureProof
{
    private readonly ShapeTextSourceTarget _target;
    private readonly int _index;
    private readonly Paragraph _source;
    private readonly StoryParagraphRunEditPlan _before, _after;
    private readonly RetainedRunSnapshot _beforeRuns, _afterRuns;
    private readonly NoteRunState[] _beforeState, _afterState;
    private readonly Run[] _initial, _acceptedRuns;
    private readonly ParagraphReplayPolicy _beforePolicy;
    private ParagraphReplayPolicy? _afterPolicy;
    private bool _applied, _started;
    private readonly NoteCharacterFormattingPolicy? _formattingPolicy;
    private readonly ShapeCharacterFormattingCapability _formattingCapability;
    private readonly bool _untrackedHeaderFooterField;
    private bool _pureAdmissionRefusal;
    internal bool PureAdmissionRefusal => _pureAdmissionRefusal;
    /// <summary>Whether this concrete accepted edit is currently published on its original source.</summary>
    public bool IsApplied => _applied;
    bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _pureAdmissionRefusal;
    private readonly string _beforeMirror;
    private string? _afterMirror;
    private readonly NoteRunState _beforeAnchor;
    private NoteRunState _afterAnchor;
    public EditShapeTextParagraphCommand(ShapeTextSourceTarget target, int paragraphIndex, Paragraph source,
        StoryParagraphRunEditPlan plan, string label = "Edit shape text")
        : this(target, paragraphIndex, source, plan, label, null, ShapeCharacterFormattingCapability.Body) { }

    /// <summary>Source-bound field insertion whose forward replay requires the original untracked, unrestricted cohort.</summary>
    public static EditShapeTextParagraphCommand ForUntrackedHeaderFooterField(ShapeTextSourceTarget target,
        int paragraphIndex, Paragraph source, StoryParagraphRunEditPlan plan)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.IsBody) throw new ArgumentException("This field capability belongs to a header/footer shape.", nameof(target));
        return new(target, paragraphIndex, source, plan, "Insert Field", null,
            ShapeCharacterFormattingCapability.Body, untrackedHeaderFooterField: true);
    }

    // Reuse the same source/run replay engine for accepted literal formatting. The existing
    // raw policy snapshot carries no note address or authority and retains no callback.
    internal EditShapeTextParagraphCommand(ShapeTextSourceTarget target, int paragraphIndex, Paragraph source,
        StoryParagraphRunEditPlan plan, NoteCharacterFormattingPolicy formattingPolicy,
        ShapeCharacterFormattingCapability capability)
        : this(target, paragraphIndex, source, plan, "Character Formatting", formattingPolicy, capability) { }

    private EditShapeTextParagraphCommand(ShapeTextSourceTarget target, int paragraphIndex, Paragraph source,
        StoryParagraphRunEditPlan plan, string label, NoteCharacterFormattingPolicy? formattingPolicy,
        ShapeCharacterFormattingCapability capability, bool untrackedHeaderFooterField = false)
    {
        _formattingPolicy = formattingPolicy; _formattingCapability = capability;
        _untrackedHeaderFooterField = untrackedHeaderFooterField;
        ArgumentNullException.ThrowIfNull(target); ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(plan);
        if (formattingPolicy is not null && ((capability == ShapeCharacterFormattingCapability.Body) != target.IsBody))
            throw new ArgumentException("The formatting capability does not belong to this shape source.", nameof(capability));
        _target = target; _index = paragraphIndex; _source = source; Label = label; _beforeMirror = target.AnchorRun.Text;
        _beforeAnchor = new(RevisionEditPlanner.CloneRunWithText(target.AnchorRun, target.AnchorRun.Text));
        target.ValidateSource(target.Document); target.ValidateParagraph(paragraphIndex, source);
        if (plan.StartOffset < 0 || plan.EndOffset < plan.StartOffset || plan.EndOffset > source.PlainText.Length
            || plan.CaretOffset < 0 || plan.CaretOffset > plan.Runs.Sum(run => run.Text.Length)
            || StoryParagraphRunEditPlanner.PlanReplace(source, plan.StartOffset, plan.EndOffset, [new Run(string.Empty)]) is null)
            throw new ArgumentException("The shape text plan has an invalid or partial atomic source range.", nameof(plan));
        var lockedBefore = source.Runs.Where(run => ShapeTextSourceTarget.Locked(run.Control?.LockMode)).Select(run => new NoteRunState(run));
        var lockedAfter = plan.Runs.Where(run => ShapeTextSourceTarget.Locked(run.Control?.LockMode)).Select(run => new NoteRunState(run));
        if (!lockedBefore.SequenceEqual(lockedAfter))
            throw new ArgumentException("The shape text plan changes locked source content outside its admitted range.", nameof(plan));
        _beforePolicy = new(source);
        _initial = source.Runs.ToArray();
        _before = new(_initial.Select(Clone).ToArray(), source.BookmarkBoundaries.ToArray(), 0, 0, 0);
        _after = plan with { Runs = plan.Runs.Select(Clone).ToArray(), BookmarkBoundaries = plan.BookmarkBoundaries.ToArray() };
        _beforeState = _before.Runs.Select(run => new NoteRunState(run)).ToArray();
        _afterState = _after.Runs.Select(run => new NoteRunState(run)).ToArray();
        _acceptedRuns = _after.Runs.Select(Clone).ToArray();
        _beforeRuns = new(_initial); _afterRuns = new(_acceptedRuns);
    }
    public string Label { get; }
    public DocumentCommandMutationKind MutationKind => _formattingPolicy is null
        ? DocumentCommandMutationKind.BodyText : DocumentCommandMutationKind.BodyFormatting;
    public int EstimatedBytes => (int)Math.Min(int.MaxValue, 384L + _beforePolicy.EstimatedBytes + (_afterPolicy?.EstimatedBytes ?? 0)
        + _beforeRuns.EstimatedBytes + _afterRuns.EstimatedBytes
        + _beforeState.Sum(state => (long)state.EstimatedBytes) + _afterState.Sum(state => (long)state.EstimatedBytes));
    public bool HasEffect(IDocumentCommandContext context)
    {
        _pureAdmissionRefusal = false;
        Validate(context, false);
        if (_formattingPolicy is not null || _untrackedHeaderFooterField) Available();
        return ShapeTextCommandAdmission.AllowsWrite(_target.Document)
            && (!_beforeState.SequenceEqual(_afterState) || !_before.BookmarkBoundaries.SequenceEqual(_after.BookmarkBoundaries));
    }
    private void Validate(IDocumentCommandContext context, bool undo)
    {
        var document = context.Document;
        _target.ValidateSource(document); _target.ValidateParagraph(_index, _source);
        if (_formattingPolicy is not null && !_started && !_formattingPolicy.InitialIsCurrent(document))
            throw ShapeTextSourceTarget.Stale();
        if (!(undo ? _afterPolicy! : _beforePolicy).SameValues(new(_source))
            || !new NoteRunState(_target.AnchorRun).Equals(undo ? _afterAnchor : _beforeAnchor)
            || _target.AnchorRun.Text != (undo ? _afterMirror : _beforeMirror)
            || !_source.Runs.SequenceEqual(undo ? _acceptedRuns : _initial, ReferenceEqualityComparer.Instance)
            || !_source.Runs.Select(run => new NoteRunState(run)).SequenceEqual(undo ? _afterState : _beforeState)
            || !_source.BookmarkBoundaries.SequenceEqual((undo ? _after : _before).BookmarkBoundaries)
            || _beforeState.Any(state => !state.IsCurrent) || _afterState.Any(state => !state.IsCurrent)) throw ShapeTextSourceTarget.Stale();
    }
    private void Available()
    {
        ShapeTextCommandAdmission.RequireWrite(_target.Document, ref _pureAdmissionRefusal);
        _target.ValidateAvailability(_source, _after.StartOffset, _after.EndOffset);
        ValidateFormattingAvailability();
        ValidateFieldForwardAvailability();
    }
    private void ValidateFieldForwardAvailability()
    {
        if (!_untrackedHeaderFooterField) return;
        _pureAdmissionRefusal = true;
        if (_target.Document.TrackRevisions || _target.Document.Protection.Mode != ProtectionMode.None
            || _target.Document.MarkedAsFinal)
            throw new InvalidOperationException("HF textbox field insertion requires an untracked, unrestricted document.");
        _pureAdmissionRefusal = false;
    }
    private void ValidateFormattingAvailability(bool requireAcceptedTracking = true)
    {
        if (_formattingPolicy is null) return;
        _pureAdmissionRefusal = true;
        // Clear retains its original untracked cohort. Generic HF Font owns a separately
        // captured tracking policy; old text and accepted inverse Undo do not replan either.
        if (_formattingCapability == ShapeCharacterFormattingCapability.HeaderFooterUntrackedClear && requireAcceptedTracking
            && (_target.Document.TrackRevisions || _target.Document.Protection.Mode != ProtectionMode.None))
            throw new InvalidOperationException("HF textbox character formatting requires an untracked, unrestricted document.");
        _formattingPolicy.ValidateAvailability(_target.Document, requireAcceptedTracking);
        _target.ValidateAvailability(_source, _after.StartOffset, _after.EndOffset);
        if (!IsLiteralFormattingRange(_source, _after.StartOffset, _after.EndOffset))
            throw new InvalidOperationException("The selected shape character-formatting range is unavailable.");
        _pureAdmissionRefusal = false;
    }
    internal static bool IsLiteralFormattingRange(Paragraph source, int from, int to)
    {
        var text = source.PlainText;
        if (from < 0 || to <= from || to > text.Length || SplitsSurrogate(from) || SplitsSurrogate(to)) return false;
        var offset = 0; var touched = false;
        foreach (var run in source.Runs)
        {
            var end = offset + run.Text.Length;
            if (Math.Min(to, end) > Math.Max(from, offset) || run.Text.Length == 0 && from < offset && offset < to)
            {
                touched = true;
                if (StoryParagraphRunEditPlanner.IsAtomic(run) || run.Revision is not (RevisionKind.None or RevisionKind.Inserted)
                    || run.NestedRevision is not null || run.MoveRevisionId is not null
                    || run.Control?.Kind is not null and not (ContentControlKind.PlainText or ContentControlKind.RichText)
                    || ShapeTextSourceTarget.Locked(run.Control?.LockMode)) return false;
            }
            offset = end;
        }
        return touched;
        bool SplitsSurrogate(int boundary) => boundary > 0 && boundary < text.Length
            && char.IsHighSurrogate(text[boundary - 1]) && char.IsLowSurrogate(text[boundary]);
    }
    public void Apply(IDocumentCommandContext context)
    {
        _pureAdmissionRefusal = false;
        if (_applied) throw ShapeTextSourceTarget.Stale();
        Validate(context, false); Available(); Publish(_after, _afterRuns);
        if (_afterMirror is null)
        {
            _target.SyncMirror(); _afterMirror = _target.AnchorRun.Text;
            _afterAnchor = new(RevisionEditPlanner.CloneRunWithText(_target.AnchorRun, _afterMirror));
        }
        else if (_target.IsDirect) _target.AnchorRun.Text = _afterMirror;
        _afterPolicy ??= new(_source);
        _applied = true; _started = true;
    }
    public void Revert(IDocumentCommandContext context)
    {
        _pureAdmissionRefusal = false;
        if (!_applied) return; Validate(context, true);
        ValidateFormattingAvailability(requireAcceptedTracking: false); Publish(_before, _beforeRuns);
        if (_target.IsDirect) _target.AnchorRun.Text = _beforeMirror;
        _applied = false;
    }
    private void Publish(StoryParagraphRunEditPlan plan, RetainedRunSnapshot runs)
    {
        var restored = runs.Restore();
        _source.Runs.EnsureCapacity(restored.Length); _source.BookmarkBoundaries.EnsureCapacity(plan.BookmarkBoundaries.Count);
        _source.Runs.Clear(); _source.Runs.AddRange(restored); _source.BookmarkBoundaries.Clear(); _source.BookmarkBoundaries.AddRange(plan.BookmarkBoundaries);
    }
    private static Run Clone(Run source) => RevisionEditPlanner.CloneRunWithText(source, source.Text);
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context)
    { _pureAdmissionRefusal = false; Validate(context, false); }
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) { _pureAdmissionRefusal = false; if (_applied) Validate(context, true); }
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context) { _pureAdmissionRefusal = false; Validate(context, false); Available(); }
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        _pureAdmissionRefusal = false; _target.CaptureReplayOwnership(capture, context); capture.Block(_source);
    }
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        _pureAdmissionRefusal = false; _target.ValidateReplayStage(context, view, apply);
        if (_formattingPolicy is not null) ValidateFormattingAvailability(requireAcceptedTracking: apply);
        if (apply) ValidateFieldForwardAvailability();
        if (!view.Read<ParagraphReplayPolicyToken>(_source, "paragraph-policy")[0].Matches(apply ? _beforePolicy : _afterPolicy!)
            || !view.Read<NoteRunState>(_target.AnchorParagraph, "note-runs")[_target.AnchorRunIndex].Equals(apply ? _beforeAnchor : _afterAnchor)
            || !ReferenceEquals(view.Read<Paragraph>(_target.Shape, "text").ElementAtOrDefault(_index), _source)
            || !view.Read<Run>(_source, "runs").SequenceEqual(apply ? _initial : _acceptedRuns, ReferenceEqualityComparer.Instance)
            || !view.Read<NoteRunState>(_source, "note-runs").SequenceEqual(apply ? _beforeState : _afterState)
            || !view.Read<BookmarkBoundary>(_source, "note-bookmarks").SequenceEqual((apply ? _before : _after).BookmarkBoundaries)
            || _beforeState.Any(state => !state.IsCurrent) || _afterState.Any(state => !state.IsCurrent)) throw ShapeTextSourceTarget.Stale();
    }
}

/// <summary>Accepted paragraph-list replacement for split/merge/paste. Original paragraph owners are restored on Undo.</summary>
public sealed class ReplaceSourceBoundShapeTextParagraphsCommand : IDocumentCommand, IDocumentCommandOwnershipPreflight,
    IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable, IDocumentCommandFailureProof
{
    private readonly ShapeTextSourceTarget _target;
    private readonly ShapeTextParagraphState[] _before, _after;
    private bool _applied;
    private bool _pureAdmissionRefusal;
    internal bool PureAdmissionRefusal => _pureAdmissionRefusal;
    /// <summary>Whether this concrete accepted edit is currently published on its original source.</summary>
    public bool IsApplied => _applied;
    bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _pureAdmissionRefusal;
    private readonly string _beforeMirror;
    private string? _afterMirror;
    private readonly NoteRunState _beforeAnchor;
    private NoteRunState _afterAnchor;
    public ReplaceSourceBoundShapeTextParagraphsCommand(ShapeTextSourceTarget target, IReadOnlyList<Paragraph> replacement,
        string label = "Edit shape text")
    {
        ArgumentNullException.ThrowIfNull(target); ArgumentNullException.ThrowIfNull(replacement);
        _target = target; Label = label; _beforeMirror = target.AnchorRun.Text;
        _beforeAnchor = new(RevisionEditPlanner.CloneRunWithText(target.AnchorRun, target.AnchorRun.Text)); target.ValidateSource(target.Document);
        _before = target.Shape.TextParagraphs.Select(paragraph => new ShapeTextParagraphState(paragraph)).ToArray();
        _after = replacement.Select(paragraph => new ShapeTextParagraphState(Clone(paragraph))).ToArray();
    }
    public string Label { get; }
    public int EstimatedBytes => (int)Math.Min(int.MaxValue, 384L + _before.Concat(_after).Sum(state => state.EstimatedBytes));
    public bool HasEffect(IDocumentCommandContext context)
    {
        _pureAdmissionRefusal = false;
        Validate(context, false);
        return ShapeTextCommandAdmission.AllowsWrite(context.Document)
            && (_before.Length != _after.Length || _before.Where((state, index) => !state.SameValues(_after[index])).Any());
    }
    private static Paragraph Clone(Paragraph source)
    {
        var clone = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        clone.Formatting = source.Formatting with { TabStops = source.Formatting.TabStops.ToArray() };
        if (source.ParagraphFormatRevision is { } revision) clone.ParagraphFormatRevision = revision with
        { PreviousParagraphFormatting = revision.PreviousParagraphFormatting with { TabStops = revision.PreviousParagraphFormatting.TabStops.ToArray() } };
        return clone;
    }
    private void Validate(IDocumentCommandContext context, bool undo)
    {
        _target.ValidateSource(context.Document);
        var expected = undo ? _after : _before;
        if (!new NoteRunState(_target.AnchorRun).Equals(undo ? _afterAnchor : _beforeAnchor)
            || _target.AnchorRun.Text != (undo ? _afterMirror : _beforeMirror)
            || !_target.Shape.TextParagraphs.SequenceEqual(expected.Select(state => state.Paragraph), ReferenceEqualityComparer.Instance)
            || _before.Concat(_after).Any(state => !state.IsCurrent)) throw ShapeTextSourceTarget.Stale();
    }
    public void Apply(IDocumentCommandContext context)
    {
        _pureAdmissionRefusal = false;
        if (_applied) throw ShapeTextSourceTarget.Stale(); Validate(context, false); Available(); Publish(_after);
        if (_afterMirror is null)
        {
            _target.SyncMirror(); _afterMirror = _target.AnchorRun.Text;
            _afterAnchor = new(RevisionEditPlanner.CloneRunWithText(_target.AnchorRun, _afterMirror));
        }
        else if (_target.IsDirect) _target.AnchorRun.Text = _afterMirror;
        _applied = true;
    }
    public void Revert(IDocumentCommandContext context)
    {
        _pureAdmissionRefusal = false;
        if (!_applied) return; Validate(context, true); Publish(_before);
        if (_target.IsDirect) _target.AnchorRun.Text = _beforeMirror;
        _applied = false;
    }
    private void Publish(ShapeTextParagraphState[] states)
    {
        _target.Shape.TextParagraphs.EnsureCapacity(states.Length);
        _target.Shape.TextParagraphs.Clear(); _target.Shape.TextParagraphs.AddRange(states.Select(state => state.Paragraph));
    }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context)
    { _pureAdmissionRefusal = false; Validate(context, false); }
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) { _pureAdmissionRefusal = false; if (_applied) Validate(context, true); }
    private void Available()
    {
        ShapeTextCommandAdmission.RequireWrite(_target.Document, ref _pureAdmissionRefusal);
        _target.ValidateAvailability();
    }
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context) { _pureAdmissionRefusal = false; Validate(context, false); Available(); }
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        _pureAdmissionRefusal = false; _target.CaptureReplayOwnership(capture, context);
        foreach (var state in _before.Concat(_after))
        {
            capture.Block(state.Paragraph);
        }
    }
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        _pureAdmissionRefusal = false; _target.ValidateReplayStage(context, view, apply);
        var expected = apply ? _before : _after;
        if (!view.Read<NoteRunState>(_target.AnchorParagraph, "note-runs")[_target.AnchorRunIndex].Equals(apply ? _beforeAnchor : _afterAnchor)
            || !view.Read<Paragraph>(_target.Shape, "text").SequenceEqual(expected.Select(state => state.Paragraph), ReferenceEqualityComparer.Instance)
            || _before.Concat(_after).Any(state => !state.MatchesRecorded(view)))
            throw ShapeTextSourceTarget.Stale();
    }
}

// These document-wide gates also apply to canonical peers without a native editor. Refuse an
// initial submission before the bus opens a committed operation; inverse history and source
// currency stay independent. The caller still plans tracking and range-specific form policy.
internal static class ShapeTextCommandAdmission
{
    internal static bool AllowsWrite(TextDocument document) =>
        !document.MarkedAsFinal && document.Protection.Mode != ProtectionMode.ReadOnly;
    // Only these sealed implementations may certify this pure guard. Arbitrary child failure
    // proofs and compensation are deliberately outside the bound-wrapper propagation seam.
    internal static bool IsPureRefusal(IDocumentCommand command) => command switch
    {
        EditShapeTextParagraphCommand edit => edit.PureAdmissionRefusal,
        ReplaceSourceBoundShapeTextParagraphsCommand replace => replace.PureAdmissionRefusal,
        PasteSourceBoundShapeTextParagraphsCommand paste => paste.PureAdmissionRefusal,
        _ => false
    };
    internal static void RequireWrite(TextDocument document, ref bool pureAdmissionRefusal)
    {
        if (AllowsWrite(document)) return;
        pureAdmissionRefusal = true; // No payload publication/delegate has run in this invocation.
        throw new InvalidOperationException("The document does not allow shape text edits.");
    }
}

// Common metadata-only value witness. Runs remain under the canonical note-runs edge, so
// earlier recorded review/format commands and later shape edits share the same phase keys.
internal readonly struct ParagraphReplayPolicyToken(Paragraph paragraph) : IEquatable<ParagraphReplayPolicyToken>
{
    private readonly ParagraphReplayPolicy _policy = new(paragraph);
    internal long EstimatedBytes => _policy.EstimatedBytes;
    public bool Equals(ParagraphReplayPolicyToken other) => _policy.SameValues(other._policy);
    public override bool Equals(object? other) => other is ParagraphReplayPolicyToken token && Equals(token);
    public override int GetHashCode() => 0;
    internal bool Matches(ParagraphReplayPolicy expected) => expected.SameValues(_policy);
}

internal sealed class ShapeTextParagraphState
{
    internal Paragraph Paragraph { get; }
    private readonly ParagraphReplayPolicy _policy;
    private readonly NoteRunState[] _runs;
    private readonly long _runBytes;
    internal ShapeTextParagraphState(Paragraph paragraph)
    {
        Paragraph = paragraph; _policy = new(paragraph); _runs = paragraph.Runs.Select(run => new NoteRunState(run)).ToArray();
        _runBytes = paragraph.Runs.Sum(run => 384L + run.Text.Length * 2L) + _runs.Sum(run => (long)run.EstimatedBytes);
    }
    internal long EstimatedBytes => 64L + _policy.EstimatedBytes + _runBytes;
    internal bool IsCurrent => SameValues(new(Paragraph));
    internal bool SameValues(ShapeTextParagraphState other) => _policy.SameValues(other._policy) && _runs.SequenceEqual(other._runs);
    internal bool MatchesRecorded(DocumentOwnershipView view) =>
        view.Read<ParagraphReplayPolicyToken>(Paragraph, "paragraph-policy")[0].Matches(_policy)
        && view.Read<NoteRunState>(Paragraph, "note-runs").SequenceEqual(_runs);
}

internal sealed class ParagraphReplayPolicy
{
    private readonly ParagraphFormatting _format;
    private readonly ParagraphFormatRevision? _revision;
    private readonly object?[] _metadata;
    private readonly string[] _names;
    private readonly BookmarkBoundary[] _boundaries;
    private readonly HeaderFooterWrapperOwnership _wrapper;
    private readonly ComplexFieldPolicy _startField, _ownerField;
    internal ParagraphReplayPolicy(Paragraph paragraph)
    {
        _format = paragraph.Formatting with { TabStops = paragraph.Formatting.TabStops.ToArray() };
        _revision = paragraph.ParagraphFormatRevision is { } revision ? revision with
        { PreviousParagraphFormatting = revision.PreviousParagraphFormatting with { TabStops = revision.PreviousParagraphFormatting.TabStops.ToArray() } } : null;
        _startField = new(paragraph.SpanningFieldStart); _ownerField = new(paragraph.SpanningFieldOwner);
        _metadata = [paragraph.StyleId, paragraph.MarkFormatting, paragraph.MarkRevision, paragraph.MarkRevisionAuthor, paragraph.MarkRevisionDateXml,
            paragraph.EndsSpanningField, paragraph.DropCap,
            paragraph.FrameHorizontalAlignment, paragraph.Frame, paragraph.LegacyTextBoxFrame, paragraph.SectionBreak, paragraph.PreservedNumbering];
        _names = paragraph.BookmarkNames.ToArray(); _boundaries = paragraph.BookmarkBoundaries.ToArray(); _wrapper = new(paragraph);
        EstimatedBytes = 512L + _startField.EstimatedBytes + _ownerField.EstimatedBytes + _metadata.LongLength * IntPtr.Size + _metadata.OfType<string>().Sum(value => 24L + value.Length * 2L)
            + _names.Sum(value => 24L + value.Length * 2L) + _boundaries.LongLength * 64
            + _format.TabStops.Count * 32L + (_revision?.PreviousParagraphFormatting.TabStops.Count ?? 0) * 32L;
    }
    internal long EstimatedBytes { get; }
    internal bool SameValues(ParagraphReplayPolicy other) => _wrapper.SameOwner(other._wrapper)
        && SameFormatting(_format, other._format) && SameRevision(_revision, other._revision)
        && _startField.SameValues(other._startField) && _ownerField.SameValues(other._ownerField)
        && _metadata.SequenceEqual(other._metadata) && _names.SequenceEqual(other._names) && _boundaries.SequenceEqual(other._boundaries);
    private static bool SameFormatting(ParagraphFormatting first, ParagraphFormatting second) =>
        (first with { TabStops = second.TabStops }) == second && first.TabStops.SequenceEqual(second.TabStops);
    private static bool SameRevision(ParagraphFormatRevision? first, ParagraphFormatRevision? second) => first is null ? second is null
        : second is not null && first.Author == second.Author && first.DateXml == second.DateXml && first.PreviousStyle == second.PreviousStyle
            && SameFormatting(first.PreviousParagraphFormatting, second.PreviousParagraphFormatting);
}

// ComplexField is a record, but its nested-field and form-dropdown collections can be mutable.
// Retain finite semantic observations, never a record reference as the complete value proof.
internal sealed class ComplexFieldPolicy
{
    private readonly object?[] _values;
    internal ComplexFieldPolicy(ComplexField? field)
    {
        var values = new List<object?>(); var active = new HashSet<ComplexField>(ReferenceEqualityComparer.Instance);
        Walk(field); _values = values.ToArray();
        EstimatedBytes = 64L + _values.LongLength * IntPtr.Size + _values.OfType<string>().Sum(value => 24L + value.Length * 2L);
        void Walk(ComplexField? current)
        {
            values.Add(current); if (current is null) return;
            if (!active.Add(current)) { values.Add("cycle"); return; }
            values.Add(current.Instruction); values.Add(current.ShowCode); values.Add(current.SimpleField); values.Add(current.Sequence);
            var form = current.FormField;
            values.Add(form is null ? null : form with { DropDownEntries = Array.Empty<string>() });
            values.Add(form?.DropDownEntries.Count ?? -1);
            if (form is not null) values.AddRange(form.DropDownEntries);
            values.Add(current.NestedFields?.Count ?? -1);
            if (current.NestedFields is not null)
                foreach (var nested in current.NestedFields)
                {
                    values.Add(nested.CachedResult); values.Add(nested.Placement); values.Add(nested.Offset); values.Add(nested.Length); Walk(nested.Field);
                }
            active.Remove(current);
        }
    }
    internal long EstimatedBytes { get; }
    internal bool SameValues(ComplexFieldPolicy other) => _values.Length == other._values.Length
        && _values.Zip(other._values).All(pair => pair.First is ComplexField || pair.Second is ComplexField
            ? ReferenceEquals(pair.First, pair.Second) : Equals(pair.First, pair.Second));
}
