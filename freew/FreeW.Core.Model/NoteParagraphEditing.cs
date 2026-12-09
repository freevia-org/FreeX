namespace FreeW.Core.Model;

/// <summary>A raw run boundary. AfterAtomic disambiguates the two sides of a textless reference/field.</summary>
public readonly record struct NoteTextPoint(Run? SourceRun, int RunIndex, int Offset, bool AfterAtomic = false);

/// <summary>Detached literal text and direct formatting; no resource, owner or run metadata is admitted.</summary>
public readonly record struct NoteLiteralFragment(string Text, RunFormatting Formatting);

internal readonly struct NoteRunState : IEquatable<NoteRunState>
{
    private readonly Run _run;
    private readonly object?[] _values;
    internal NoteRunState(Run run) { _run = run; _values = Read(run); }
    private static object?[] Read(Run run) => [run.Text, run.Formatting, run.Image, run.Equation, run.Shape, run.WordArt, run.Chart, run.EmbeddedObject, run.SmartArt, run.PreservedDrawing, run.PreservedDrawingPreview, run.DrawingGroup, run.StyleId, run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip, run.SubDocument, run.FieldKind, run.FieldLocked, run.FieldCodeVisible, run.TableFormula, run.Citation, run.CrossReference, run.ComplexField, run.FootnoteId, run.EndnoteId, run.NoteReferenceMark, run.CommentId, run.IsCommentReference, run.IsPageBreak, run.IsColumnBreak, run.Revision, run.Control, run.RevisionAuthor, run.RevisionDateXml, run.NestedRevision, run.FormatRevision, run.MoveRevisionId, run.Ruby];
    internal bool IsCurrent => Same(_values, Read(_run));
    public bool Equals(NoteRunState other) => Same(_values, other._values);
    public override bool Equals(object? other) => other is NoteRunState state && Equals(state);
    public override int GetHashCode() => _values.Length;
    internal int EstimatedBytes => 64 + _values.Length * IntPtr.Size;
    private static bool Same(object?[] left, object?[] right) => left.Length == right.Length && left.Zip(right).All(pair =>
        ReferenceEquals(pair.First, pair.Second) || pair.First is string a && pair.Second is string b && a == b
        || pair.First is RunFormatting leftFormat && pair.Second is RunFormatting rightFormat && leftFormat == rightFormat
        || pair.First is FormatRevision leftRevision && pair.Second is FormatRevision rightRevision && leftRevision == rightRevision
        || pair.First is not null && pair.Second is not null && pair.First.GetType().IsValueType && pair.First.GetType() == pair.Second.GetType() && pair.First.Equals(pair.Second));
}

// Only the new typed formatting path uses this policy. Text/FormField commands keep their
// existing admission and history behavior; accepted formatting payloads never recompute tracking.
internal sealed class NoteCharacterFormattingPolicy(TextDocument document)
{
    private readonly ProtectionSettings _protection = document.Protection;
    private readonly bool _final = document.MarkedAsFinal, _tracked = document.TrackRevisions,
        _suppressed = document.DoNotTrackFormatting;
    internal bool TrackFormatting { get; } = document.Protection.Mode == ProtectionMode.TrackChangesOnly
        || document.TrackRevisions && !document.DoNotTrackFormatting;
    internal bool InitialIsCurrent(TextDocument current) => current.Protection == _protection
        && current.MarkedAsFinal == _final && current.TrackRevisions == _tracked && current.DoNotTrackFormatting == _suppressed;
    internal void ValidateAvailability(TextDocument current, bool requireAcceptedTracking = true)
    {
        if (current.MarkedAsFinal || current.Protection.Mode is not (ProtectionMode.None or ProtectionMode.TrackChangesOnly)
            || requireAcceptedTracking && current.Protection.Mode == ProtectionMode.TrackChangesOnly && !TrackFormatting)
            throw new InvalidOperationException("The note character-formatting payload is unavailable under the current protection policy.");
    }
}

/// <summary>One prepared same-paragraph edit. The paragraph and its block envelope never change identity.</summary>
public sealed class NoteParagraphRunEditCommand : IDocumentCommand, INoteOwnedCommand,
    IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable,
    IDocumentCommandFailureProof
{
    private readonly NoteParagraphAddress _address;
    private readonly StoryParagraphRunEditPlan _before;
    private readonly StoryParagraphRunEditPlan _after;
    private readonly NoteRunState[] _beforeState;
    private readonly NoteRunState[] _afterState;
    private readonly Run[] _initialRuns;
    private readonly RetainedRunSnapshot _beforeRuns;
    private readonly RetainedRunSnapshot _afterRuns;
    private readonly ContentControl?[] _affectedControls;
    private readonly Run[] _afterOwners;
    private readonly NoteCharacterFormattingPolicy? _formattingPolicy;
    private readonly ParagraphReplayPolicy? _formattingSourcePolicy;
    private bool _pureRefusal;
    private bool _applied;
    private bool _started;
    internal NoteParagraphRunEditCommand(NoteParagraphAddress address, StoryParagraphRunEditPlan after, IEnumerable<Run> targets,
        NoteCharacterFormattingPolicy? formattingPolicy = null)
    {
        _formattingPolicy = formattingPolicy;
        _formattingSourcePolicy = formattingPolicy is null ? null : new(address.Paragraph);
        _address = address; address.Validate();
        _initialRuns = address.Paragraph.Runs.ToArray();
        _before = new(_initialRuns.Select(Clone).ToArray(), address.Paragraph.BookmarkBoundaries.ToArray(), 0, 0, 0);
        _after = after with { Runs = after.Runs.Select(Clone).ToArray(), BookmarkBoundaries = after.BookmarkBoundaries.ToArray() };
        _beforeRuns = new(_initialRuns);
        _afterOwners = _after.Runs.Select(Clone).ToArray();
        _afterRuns = new(_afterOwners);
        _beforeState = _before.Runs.Select(run => new NoteRunState(run)).ToArray();
        _afterState = _after.Runs.Select(run => new NoteRunState(run)).ToArray();
        _affectedControls = targets.Select(run => run.Control).ToArray();
    }
    internal StoryParagraphRunEditPlan AfterPlan => _after;
    internal IReadOnlyList<Run> AdmittedSourceRuns => Array.AsReadOnly(_initialRuns);
    public NoteStoryOwner Owner => _address.Owner;
    public string Label => _formattingPolicy is null ? "Edit Note Text" : "Character Formatting";
    public DocumentCommandMutationKind MutationKind => _formattingPolicy is not null
        ? DocumentCommandMutationKind.BodyFormatting : _affectedControls.Any(control => control is not null)
        || _address.Paragraph.BlockContentControl is not null
        || _address.Container.Path.Any(step => step.Row.RowContentControl is not null || step.Cell.CellContentControl is not null)
            ? DocumentCommandMutationKind.FormField : DocumentCommandMutationKind.BodyText;
    public int EstimatedBytes => (int)Math.Min(int.MaxValue, 256L + (_before.Runs.Count + (long)_after.Runs.Count) * 256
        + _beforeRuns.EstimatedBytes + _afterRuns.EstimatedBytes + (_formattingSourcePolicy?.EstimatedBytes ?? 0));
    public bool HasEffect(IDocumentCommandContext context)
    {
        Validate(context, false);
        return _formattingPolicy is null || !_beforeState.SequenceEqual(_afterState)
            || !_before.BookmarkBoundaries.SequenceEqual(_after.BookmarkBoundaries);
    }
    bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _formattingPolicy is not null && _pureRefusal;
    private void Validate(IDocumentCommandContext context, bool undo)
    {
        _pureRefusal = false;
        var document = context.Document;
        _pureRefusal = _formattingPolicy is not null;
        if (!ReferenceEquals(document, Owner.Document)) throw Owner.Error("The note edit has a foreign document.");
        _address.Validate();
        if (_formattingPolicy is not null && (!_started && (!_formattingPolicy.InitialIsCurrent(document)
                || !_formattingSourcePolicy!.SameValues(new(_address.Paragraph)))
            || !HeaderFooterStoryStructure.SameReferences(_address.Paragraph.Runs, undo ? _afterOwners : _initialRuns)))
            throw Owner.Error("The note character-formatting source or policy changed.");
        var expected = undo ? _after : _before;
        if (!_started && !HeaderFooterStoryStructure.SameReferences(_address.Paragraph.Runs, _initialRuns)
            || !_address.Paragraph.Runs.Select(run => new NoteRunState(run)).SequenceEqual(undo ? _afterState : _beforeState)
            || !_address.Paragraph.BookmarkBoundaries.SequenceEqual(expected.BookmarkBoundaries)
            || _afterState.Any(state => !state.IsCurrent) || _beforeState.Any(state => !state.IsCurrent))
            throw Owner.Error("The planned note run payload has changed.");
        // Public lists have no reverse-owner registry. The selected note's node/control graph
        // must not acquire a second body/story parent, including a foreign wrapper ancestor.
        // Recording remains paragraph/path-scoped; this wider read is the integrity preflight.
        NoteGraphOwnership.ValidateCurrent(Owner);
    }
    internal void ValidateAvailability(bool requireAcceptedTracking = true)
    {
        _formattingPolicy?.ValidateAvailability(Owner.Document, requireAcceptedTracking);
        _address.ValidateContentLocks();
        if (_affectedControls.Any(control => Locked(control?.LockMode))) throw Owner.Error("The affected note text is content locked.");
    }
    private static bool Locked(ContentControlLockMode? mode) => mode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked;
    public void Apply(IDocumentCommandContext context)
    {
        if (_applied) throw Owner.Error("The note run edit is already applied.");
        Validate(context, false); ValidateAvailability(); Publish(_after); _applied = true; _started = true;
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied) return;
        Validate(context, true); ValidateAvailability(requireAcceptedTracking: false); Publish(_before); _applied = false;
    }
    private void Publish(StoryParagraphRunEditPlan plan)
    {
        var p = _address.Paragraph;
        var runs = (ReferenceEquals(plan, _after) ? _afterRuns : _beforeRuns).Restore();
        p.Runs.EnsureCapacity(runs.Length); p.BookmarkBoundaries.EnsureCapacity(plan.BookmarkBoundaries.Count);
        _pureRefusal = false;
        p.Runs.Clear(); p.Runs.AddRange(runs); p.BookmarkBoundaries.Clear(); p.BookmarkBoundaries.AddRange(plan.BookmarkBoundaries);
    }
    // Templates remain detached from the admitted runs restored to the canonical paragraph.
    private static Run Clone(Run source) => RevisionEditPlanner.CloneRunWithText(source, source.Text);
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Validate(context, false);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) => Validate(context, true);
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context) { Validate(context, false); ValidateAvailability(); }
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        _address.Capture(capture);
        capture.Add(_address.Paragraph, "note-runs", () => _address.Paragraph.Runs.Select(run => (object?)new NoteRunState(run)).ToArray());
        capture.Add(_address.Paragraph, "note-bookmarks", () => _address.Paragraph.BookmarkBoundaries.Cast<object?>().ToArray());
    }
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        if (_formattingPolicy is not null)
        {
            var document = context.Document;
            if (!ReferenceEquals(document, Owner.Document)) throw Owner.Error("The note formatting replay has a foreign document.");
            if (apply) _formattingPolicy.ValidateAvailability(document);
            if (!view.Read<Run>(_address.Paragraph, "runs").SequenceEqual(apply ? _initialRuns : _afterOwners, ReferenceEqualityComparer.Instance)
                || !view.Read<NoteRunState>(_address.Paragraph, "note-runs").SequenceEqual(apply ? _beforeState : _afterState)
                || !view.Read<BookmarkBoundary>(_address.Paragraph, "note-bookmarks").SequenceEqual(apply ? _before.BookmarkBoundaries : _after.BookmarkBoundaries))
                throw Owner.Error("The recorded note character-formatting source changed.");
        }
        _address.ValidateStage(view);
        if (_beforeState.Any(state => !state.IsCurrent) || _afterState.Any(state => !state.IsCurrent))
            throw Owner.Error("A retained note run changed outside its history.");
        // Locks are checked without assuming this child's intermediate list is currently attached.
        foreach (var step in _address.Container.Path)
            if (Locked(step.Row.RowContentControl?.Properties.LockMode) || Locked(step.Cell.CellContentControl?.Properties.LockMode))
                throw Owner.Error("The note cell is content locked.");
        for (var control = _address.Paragraph.BlockContentControl; control is not null; control = control.Parent)
            if (Locked(control.LockMode)) throw Owner.Error("The note paragraph is content locked.");
        if (_affectedControls.Any(control => Locked(control?.LockMode))) throw Owner.Error("The affected note text is content locked.");
    }
}

public static class NoteLiteralEditPlanner
{
    private sealed record TrackedEdit(string Author, string? DateXml, bool AdvancePastKeptText);

    public static NoteParagraphRunEditCommand? Prepare(NoteParagraphAddress address, NoteTextPoint start, NoteTextPoint end,
        string text, RunFormatting? formatting = null) => PrepareCore(address, start, end, text, formatting, null);

    public static NoteParagraphRunEditCommand? PrepareNamedStyleInsertion(NoteParagraphAddress address, NoteTextPoint point,
        string text, RunFormatting formatting, string styleId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(styleId);
        if (address.Owner.Document.TrackRevisions || address.Owner.Document.Protection.Mode == ProtectionMode.TrackChangesOnly
            || string.IsNullOrEmpty(text)) return null;
        return PrepareCore(address, point, point, text, formatting, null, insertionStyleId: styleId);
    }

    public static NoteParagraphRunEditCommand? PrepareTracked(NoteParagraphAddress address, NoteTextPoint start, NoteTextPoint end,
        string text, string author, string? dateXml, RunFormatting? formatting = null, bool advancePastKeptText = false)
    {
        ArgumentNullException.ThrowIfNull(author);
        return PrepareCore(address, start, end, text, formatting, null, new(author, dateXml, advancePastKeptText));
    }

    public static NoteParagraphRunEditCommand? PrepareRichLiteralRuns(NoteParagraphAddress address, NoteTextPoint start,
        NoteTextPoint end, IReadOnlyList<NoteLiteralFragment> fragments)
    {
        ArgumentNullException.ThrowIfNull(fragments);
        var payload = fragments.ToArray();
        foreach (var fragment in payload)
        {
            ArgumentNullException.ThrowIfNull(fragment.Text); ArgumentNullException.ThrowIfNull(fragment.Formatting);
        }
        return PrepareCore(address, start, end, string.Concat(payload.Select(fragment => fragment.Text)), null, payload);
    }

    public static NoteParagraphRunEditCommand? PrepareTrackedLiteralRuns(NoteParagraphAddress address, NoteTextPoint start,
        NoteTextPoint end, IReadOnlyList<NoteLiteralFragment> fragments, string author, string? dateXml)
    {
        ArgumentNullException.ThrowIfNull(fragments); ArgumentNullException.ThrowIfNull(author);
        var payload = fragments.ToArray();
        foreach (var fragment in payload)
        {
            ArgumentNullException.ThrowIfNull(fragment.Text); ArgumentNullException.ThrowIfNull(fragment.Formatting);
        }
        return PrepareCore(address, start, end, string.Concat(payload.Select(fragment => fragment.Text)), null, payload,
            new(author, dateXml, false));
    }

    private static NoteParagraphRunEditCommand? PrepareCore(NoteParagraphAddress address, NoteTextPoint start, NoteTextPoint end,
        string text, RunFormatting? formatting, IReadOnlyList<NoteLiteralFragment>? fragments, TrackedEdit? tracked = null, string? insertionStyleId = null)
    {
        ArgumentNullException.ThrowIfNull(address); ArgumentNullException.ThrowIfNull(text); address.Validate();
        var source = address.Paragraph;
        if (!TryOffset(source, start, out var from) || !TryOffset(source, end, out var to) || to < from
            || text.IndexOfAny(['\r', '\n']) >= 0) return null;
        var collapsed = start == end;
        if (!collapsed && from == to || collapsed && text.Length == 0) return null;
        var targets = new List<Run>();
        Run? prototype = null;
        StoryParagraphRunEditPlan? plan;
        if (collapsed)
        {
            var run = start.SourceRun;
            if (run is not null && StoryParagraphRunEditPlanner.IsAtomic(run) && run.Control is not null) return null;
            if (run is not null && !StoryParagraphRunEditPlanner.IsAtomic(run)) prototype = run;
            if (prototype?.Control is { Kind: not (ContentControlKind.RichText or ContentControlKind.PlainText) }) return null;
            if (prototype is not null) targets.Add(prototype);
            var insideLiteral = run is not null && !StoryParagraphRunEditPlanner.IsAtomic(run) && start.Offset > 0 && start.Offset < run.Text.Length;
            var inserted = InsertedRuns(source, prototype, text, formatting, fragments, insideLiteral, tracked, insertionStyleId);
            if (run is null) plan = new(inserted, source.BookmarkBoundaries.ToArray(), 0, 0, text.Length);
            else
            {
                var replacement = new List<Run>();
                if (StoryParagraphRunEditPlanner.IsAtomic(run))
                {
                    var copy = RevisionEditPlanner.CloneRunWithText(run, run.Text);
                    if (start.AfterAtomic) { replacement.Add(copy); replacement.AddRange(inserted); }
                    else { replacement.AddRange(inserted); replacement.Add(copy); }
                }
                else
                {
                    if (start.Offset > 0) replacement.Add(RevisionEditPlanner.CloneRunWithText(run, run.Text[..start.Offset]));
                    replacement.AddRange(inserted);
                    if (start.Offset < run.Text.Length) replacement.Add(RevisionEditPlanner.CloneRunWithText(run, run.Text[start.Offset..]));
                }
                plan = StoryParagraphRunEditPlanner.PlanReplaceRuns(source, start.RunIndex, 1, replacement);
            }
        }
        else
        {
            var offset = 0;
            foreach (var run in source.Runs)
            {
                var next = offset + run.Text.Length;
                if (Math.Min(to, next) > Math.Max(from, offset)
                    || run.Text.Length == 0 && start.RunIndex <= source.Runs.IndexOf(run) && source.Runs.IndexOf(run) < end.RunIndex)
                {
                    if (StoryParagraphRunEditPlanner.IsAtomic(run) || run.Control?.Kind is not null and not (ContentControlKind.PlainText or ContentControlKind.RichText)) return null;
                    targets.Add(run);
                }
                offset = next;
            }
            if (targets.Count == 0 || targets.Any(run => !ReferenceEquals(run.Control, targets[0].Control))) return null;
            prototype = targets[0];
            var inserted = InsertedRuns(source, prototype, text, formatting, fragments, inheritHyperlink: true, tracked, insertionStyleId);
            if (tracked is null)
                plan = StoryParagraphRunEditPlanner.PlanReplace(source, from, to, inserted);
            else
            {
                // Retain deleted source text and its metadata. An author's own pending insertion
                // is withdrawn instead; a repeated deletion of already-deleted text is a no-op.
                var retained = new List<Run>(); var raw = 0; var changed = false;
                foreach (var run in source.Runs)
                {
                    var endOffset = raw + run.Text.Length;
                    var low = Math.Max(from, raw); var high = Math.Min(to, endOffset);
                    if (high > low)
                    {
                        if (run.Revision == RevisionKind.Inserted && run.RevisionAuthor == tracked.Author)
                            changed = true;
                        else
                        {
                            var deleted = RevisionEditPlanner.CloneRunWithText(run, run.Text[(low - raw)..(high - raw)]);
                            if (deleted.Revision != RevisionKind.Deleted)
                            {
                                deleted.Revision = RevisionKind.Deleted; deleted.RevisionAuthor = tracked.Author;
                                deleted.RevisionDateXml = tracked.DateXml; changed = true;
                            }
                            retained.Add(deleted);
                        }
                    }
                    raw = endOffset;
                }
                if (!changed && inserted.Length == 0) return null;
                Run[] replacement = [.. inserted, .. retained];
                if (replacement.Length == 0 && prototype.Control is not null)
                {
                    // Keep the editable control's empty anchor after withdrawing its text, but
                    // do not leave a phantom tracked insertion on that derived placeholder.
                    var anchor = RevisionEditPlanner.CloneRunWithText(prototype, "");
                    anchor.Revision = RevisionKind.None; anchor.RevisionAuthor = null; anchor.RevisionDateXml = null;
                    replacement = [anchor];
                }
                plan = StoryParagraphRunEditPlanner.PlanReplace(source, from, to, replacement);
                if (plan is not null)
                    plan = plan with { CaretOffset = from + (text.Length == 0 && tracked.AdvancePastKeptText
                        ? retained.Sum(run => run.Text.Length) : text.Length) };
            }
        }
        if (plan is null || targets.Any(run => run.MoveRevisionId is not null
            || tracked is null && run.Revision != RevisionKind.None
            // Existing nested/foreign marks need their own review-resolution policy.
            // Do not erase their authors to manufacture an ordinary deletion.
            || tracked is not null && (run.NestedRevision is not null
                || run.Revision != RevisionKind.None && run.RevisionAuthor != tracked.Author))) return null;
        if (tracked is not null && collapsed) plan = plan with { CaretOffset = from + text.Length };
        var command = new NoteParagraphRunEditCommand(address, plan, targets);
        try { command.ValidateAvailability(); } catch (InvalidOperationException) { return null; }
        return command;
    }
    private static Run[] InsertedRuns(Paragraph source, Run? prototype, string text, RunFormatting? formatting,
        IReadOnlyList<NoteLiteralFragment>? fragments, bool inheritHyperlink, TrackedEdit? tracked, string? insertionStyleId)
    {
        var payload = fragments ?? new[] { new NoteLiteralFragment(text, formatting ?? prototype?.Formatting ?? ParagraphMarkFormatting.GetRawSeed(source)) };
        return payload.Where(fragment => fragment.Text.Length > 0).Select(fragment => new Run(fragment.Text, fragment.Formatting)
        {
            StyleId = insertionStyleId ?? prototype?.StyleId, Control = prototype?.Control,
            HyperlinkUrl = inheritHyperlink ? prototype?.HyperlinkUrl : null,
            HyperlinkAnchor = inheritHyperlink ? prototype?.HyperlinkAnchor : null,
            HyperlinkTooltip = inheritHyperlink ? prototype?.HyperlinkTooltip : null,
            Revision = tracked is null ? RevisionKind.None : RevisionKind.Inserted,
            RevisionAuthor = tracked?.Author, RevisionDateXml = tracked?.DateXml,
        }).ToArray();
    }

    /// <summary>Formats a nonempty raw literal range on one captured paragraph. Atomic runs are preserved, never inferred from cached text.</summary>
    public static NoteParagraphRunEditCommand? PrepareFormatting(NoteParagraphAddress address, int from, int to,
        Func<RunFormatting, RunFormatting> transform) => PrepareFormattingCore(address, from, to, transform, null);

    /// <summary>Prepares formatting-owned literal character changes with an explicit style-link
    /// operation. Selected atomic content, paragraph marks and text revisions retain their fences.</summary>
    public static NoteParagraphRunEditCommand? PrepareFormatting(NoteParagraphAddress address, int from, int to,
        Func<RunFormatting, RunFormatting> transform, CharacterStyleUpdate styleUpdate,
        string? revisionAuthor = null, string? revisionDateXml = null)
    {
        ArgumentNullException.ThrowIfNull(address); ArgumentNullException.ThrowIfNull(transform); address.Validate();
        var source = address.Paragraph; var document = address.Owner.Document; var text = source.PlainText;
        static bool SplitsSurrogate(string value, int boundary) => boundary > 0 && boundary < value.Length
            && char.IsHighSurrogate(value[boundary - 1]) && char.IsLowSurrogate(value[boundary]);
        if (from < 0 || to <= from || to > text.Length || SplitsSurrogate(text, from) || SplitsSurrogate(text, to)) return null;
        var targets = new List<Run>(); var offset = 0;
        foreach (var run in source.Runs)
        {
            var end = offset + run.Text.Length;
            if (Math.Min(to, end) > Math.Max(from, offset) || run.Text.Length == 0 && from < offset && offset < to)
            {
                if (StoryParagraphRunEditPlanner.IsAtomic(run) || run.Revision is not (RevisionKind.None or RevisionKind.Inserted)
                    || run.NestedRevision is not null || run.MoveRevisionId is not null
                    || run.Control?.Kind is not null and not (ContentControlKind.PlainText or ContentControlKind.RichText)) return null;
                targets.Add(run);
            }
            offset = end;
        }
        if (targets.Count == 0 || targets.Any(run => run.Control?.LockMode is
            ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked)) return null;
        var policy = new NoteCharacterFormattingPolicy(document);
        try { policy.ValidateAvailability(document); address.ValidateContentLocks(); }
        catch (InvalidOperationException) { return null; }
        var runs = source.Runs.ToArray(); var values = runs.Select(run => new NoteRunState(run)).ToArray();
        var paragraphPolicy = new ParagraphReplayPolicy(source);
        // This formatting snapshot owns run values, not replacement object graphs. An
        // unselected image/shape/field keeps its original payload owner and cannot create a no-op edit.
        var detached = new Paragraph();
        detached.Runs.AddRange(runs.Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text)));
        detached.BookmarkBoundaries.AddRange(source.BookmarkBoundaries);
        var after = LiteralCharacterFormattingPlanner.Prepare(detached, from, to, transform, styleUpdate,
            policy.TrackFormatting, revisionAuthor, revisionDateXml);
        // Transform delegates are caller code. The original owner/raw source is checked last;
        // an equal-data replacement or callback mutation never acquires the captured authority.
        if (!address.IsCurrent || !policy.InitialIsCurrent(document)
            || !paragraphPolicy.SameValues(new(source)) || !HeaderFooterStoryStructure.SameReferences(source.Runs, runs)
            || !source.Runs.Select(run => new NoteRunState(run)).SequenceEqual(values)) return null;
        var command = new NoteParagraphRunEditCommand(address, after, targets, policy);
        try { command.ValidateAvailability(); } catch (InvalidOperationException) { return null; }
        return command;
    }

    /// <summary>Links a selected literal range to its named character style without interpreting atomic
    /// display caches or loosening the ordinary note formatting/revision/control fences.</summary>
    public static NoteParagraphRunEditCommand? PrepareNamedStyle(NoteParagraphAddress address, int from, int to,
        string styleId, RunFormatting styleFormatting)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentException.ThrowIfNullOrWhiteSpace(styleId);
        ArgumentNullException.ThrowIfNull(styleFormatting);
        if (address.Owner.Document.TrackRevisions || address.Owner.Document.Protection.Mode == ProtectionMode.TrackChangesOnly) return null;
        // The caller supplies the same resolved style overlay used by ordinary named-style commands.
        // This payload contains values only; no native editor or late selection callback is retained.
        return PrepareFormattingCore(address, from, to, formatting => OverlayNamedStyle(formatting, styleFormatting), styleId);
    }

    private static RunFormatting OverlayNamedStyle(RunFormatting formatting, RunFormatting style) => formatting with
    {
        Bold = formatting.Bold || style.Bold, Italic = formatting.Italic || style.Italic,
        Underline = formatting.Underline || style.Underline, Strikethrough = formatting.Strikethrough || style.Strikethrough,
        DoubleStrikethrough = formatting.DoubleStrikethrough || style.DoubleStrikethrough,
        Hidden = formatting.Hidden || style.Hidden, WebHidden = formatting.WebHidden || style.WebHidden,
        NoProof = formatting.NoProof || style.NoProof, SmallCaps = formatting.SmallCaps || style.SmallCaps,
        AllCaps = formatting.AllCaps || style.AllCaps, FontFamily = style.FontFamily ?? formatting.FontFamily,
        FontSizePt = style.FontSizePt ?? formatting.FontSizePt, ColorHex = style.ColorHex ?? formatting.ColorHex,
        HighlightColorHex = style.HighlightColorHex ?? formatting.HighlightColorHex,
    };

    private static NoteParagraphRunEditCommand? PrepareFormattingCore(NoteParagraphAddress address, int from, int to,
        Func<RunFormatting, RunFormatting> transform, string? styleId)
    {
        ArgumentNullException.ThrowIfNull(address); ArgumentNullException.ThrowIfNull(transform); address.Validate();
        var source = address.Paragraph; var text = source.PlainText;
        static bool SplitsSurrogate(string value, int boundary) => boundary > 0 && boundary < value.Length
            && char.IsHighSurrogate(value[boundary - 1]) && char.IsLowSurrogate(value[boundary]);
        if (from < 0 || to <= from || to > text.Length || address.Owner.Document.TrackRevisions
            || SplitsSurrogate(text, from) || SplitsSurrogate(text, to)) return null;
        var targets = new List<Run>(); var offset = 0;
        foreach (var run in source.Runs)
        {
            var end = offset + run.Text.Length;
            if (Math.Min(to, end) > Math.Max(from, offset) || run.Text.Length == 0 && from < offset && offset < to)
            {
                if (StoryParagraphRunEditPlanner.IsAtomic(run) || run.Revision != RevisionKind.None || run.MoveRevisionId is not null
                    || run.Control?.Kind is not null and not (ContentControlKind.PlainText or ContentControlKind.RichText)) return null;
                targets.Add(run);
            }
            offset = end;
        }
        if (targets.Count == 0) return null;
        var clone = DocumentModelCloner.CloneParagraphTextRange(source, from, to, RevisionClonePolicy.Preserve,
            transform, preserveUnselectedText: true);
        if (styleId is not null)
        {
            var position = 0;
            foreach (var run in clone.Runs)
            {
                var end = position + run.Text.Length;
                if (Math.Min(to, end) > Math.Max(from, position)) run.StyleId = styleId;
                position = end;
            }
        }
        var command = new NoteParagraphRunEditCommand(address,
            new(clone.Runs.ToArray(), clone.BookmarkBoundaries.ToArray(), from, to, to), targets);
        try { command.ValidateAvailability(); } catch (InvalidOperationException) { return null; }
        return command;
    }

    public static bool TryOffset(Paragraph source, NoteTextPoint point, out int offset)
    {
        offset = 0;
        if (source.Runs.Count == 0) return point.SourceRun is null && point.RunIndex == 0 && point.Offset == 0;
        if (point.RunIndex < 0 || point.RunIndex >= source.Runs.Count || !ReferenceEquals(source.Runs[point.RunIndex], point.SourceRun)) return false;
        var run = point.SourceRun!;
        if (point.Offset < 0 || point.Offset > run.Text.Length || point.Offset > 0 && point.Offset < run.Text.Length
            && char.IsHighSurrogate(run.Text[point.Offset - 1]) && char.IsLowSurrogate(run.Text[point.Offset])) return false;
        if (StoryParagraphRunEditPlanner.IsAtomic(run))
        {
            if (point.Offset != 0 && point.Offset != run.Text.Length
                || run.Text.Length > 0 && point.AfterAtomic != (point.Offset == run.Text.Length)) return false;
        }
        else if (point.AfterAtomic) return false;
        offset = source.Runs.Take(point.RunIndex).Sum(item => item.Text.Length) + point.Offset;
        return true;
    }
}
