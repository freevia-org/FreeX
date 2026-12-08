using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    /// <summary>A transient native style intent. It is acquired before a gallery or modal takes
    /// focus and is never installed into accepted document history.</summary>
    public sealed class NamedStyleTarget
    {
        internal NamedStyleTarget(DocumentView owner, object capture) { Owner = owner; Capture = capture; }
        internal DocumentView Owner { get; }
        internal object Capture { get; }
    }

    private sealed record NamedStyleParagraph(Paragraph Source, ParagraphFormattingTarget? Owner,
        NoteParagraphAddress? Note, string? Style, ParagraphFormatting Formatting, RunFormatting? Mark,
        BookmarkBoundary[] Bookmarks, string[] BookmarkNames, NamedStyleRunWitness[] Runs);
    private sealed record NamedStyleCapture(TextDocument Document, DocumentCommandBus Binding, object Owner,
        object BindingIdentity, TextCaretState Caret, string SelectedText,
        (int TableBlock, int Row, int Col)? RectangleAnchor, (int TableBlock, int Row, int Col)? RectangleFocus,
        NamedStyleParagraph[] Paragraphs, DocumentFormattingTextRange[] Ranges, FontTarget? Font,
        NativeNoteCaret? NoteCaret, NativeNoteCaret? NoteAnchor);
    private sealed record NamedStyleRunWitness(Run Source, object?[] Values)
    {
        public static NamedStyleRunWitness Capture(Run run) => new(run, Read(run));
        public bool IsCurrent => Values.Zip(Read(Source)).All(pair => ReferenceEquals(pair.First, pair.Second)
            || pair.First is string a && pair.Second is string b && a == b
            || pair.First is RunFormatting first && pair.Second is RunFormatting second && first == second
            || pair.First is FormatRevision oldRevision && pair.Second is FormatRevision revision && oldRevision == revision
            || pair.First is not null && pair.Second is not null && pair.First.GetType().IsValueType
                && pair.First.GetType() == pair.Second.GetType() && pair.First.Equals(pair.Second));
        private static object?[] Read(Run run) => [run.Text, run.Formatting, run.Image, run.Equation, run.Shape,
            run.WordArt, run.Chart, run.EmbeddedObject, run.SmartArt, run.PreservedDrawing, run.PreservedDrawingPreview,
            run.DrawingGroup, run.StyleId, run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip, run.SubDocument,
            run.FieldKind, run.FieldLocked, run.FieldCodeVisible, run.TableFormula, run.Citation, run.CrossReference,
            run.ComplexField, run.FootnoteId, run.EndnoteId, run.NoteReferenceMark, run.CommentId, run.IsCommentReference,
            run.IsPageBreak, run.IsColumnBreak, run.Revision, run.Control, run.RevisionAuthor, run.RevisionDateXml,
            run.NestedRevision, run.FormatRevision, run.MoveRevisionId, run.Ruby];
    }

    public NamedStyleTarget? CaptureNamedStyleTarget()
    {
        if (HasHeaderFooterShapeCaretDomain) return null; // Typed HF formatting follow-through is not implemented in this unit.
        if (IsEditingLocked || HasBoundHistory && !IsBoundHistoryCurrent || CurrentFindNestedCueIsActive()) return null;
        try
        {
            var owners = SelectedParagraphFormattingTargets();
            var noteOwner = CurrentNoteInputOwner();
            var sources = owners.Select(owner => owner.Paragraph).ToList();
            if (_nativeNoteCaret is { } native)
            {
                if (!NativeNoteTargetIsCurrent(native.Target)) return null;
                if (_nativeNoteAnchor is { } anchor && !ReferenceEquals(anchor.Target.Address.Paragraph, native.Target.Address.Paragraph)) return null;
                sources = [native.Target.Address.Paragraph];
            }
            var ranges = SelectionFormattingRanges().ToArray();
            var font = ResolveFontTarget();
            if (sources.Count == 0 && font is null) return null;
            // Font target acquisition has its own owner/lock fences. Its body/cell offsets were
            // historically display coordinates. Reuse the canonical clipboard mapping, including
            // note label/field expansions, rather than subtracting a guessed marker length.
            if (font is { Spans.Count: > 0 } && ranges.Length > 0)
            {
                var spans = new List<FontSpan>();
                foreach (var range in ranges)
                {
                    var original = font.Spans.FirstOrDefault(span => ReferenceEquals(span.Paragraph, range.Paragraph));
                    if (original is null) return null;
                    var source = range.Paragraph;
                    spans.Add(original with { Start = range.StartOffset, End = range.EndOffset,
                        IncludesMark = range.IncludesParagraphMark,
                        Allowed = () => original.SourceOwner?.CanFormat == true
                            && FontParagraphRangeIsEditable(source, range.StartOffset, range.EndOffset) });
                }
                font = font with { Spans = spans };
            }
            var paragraphs = sources.Select(source => new NamedStyleParagraph(source,
                owners.FirstOrDefault(owner => ReferenceEquals(owner.Paragraph, source)),
                noteOwner?.ParagraphAddress(source), source.StyleId, source.Formatting, source.MarkFormatting,
                source.BookmarkBoundaries.ToArray(), source.BookmarkNames.ToArray(),
                source.Runs.Select(NamedStyleRunWitness.Capture).ToArray())).ToArray();
            var capture = new NamedStyleCapture(_doc, _bus, CommandOwnerIdentity, _caretBindingIdentity,
                CaptureTextCaretState(), SelectedText, _cellBlockAnchor, _cellBlockFocus, paragraphs, ranges, font,
                _nativeNoteCaret, _nativeNoteAnchor);
            return new(this, capture);
        }
        catch (InvalidOperationException) { return null; }
    }

    public bool IsNamedStyleTargetCurrent(NamedStyleTarget target)
    {
        if (!ReferenceEquals(target.Owner, this) || target.Capture is not NamedStyleCapture capture
            || !ReferenceEquals(capture.Document, _doc) || !ReferenceEquals(capture.Binding, _bus)
            || !ReferenceEquals(capture.Owner, CommandOwnerIdentity) || !ReferenceEquals(capture.BindingIdentity, _caretBindingIdentity)
            || IsEditingLocked || HasBoundHistory && !IsBoundHistoryCurrent || _bus.IsUndoGroupOpen
            || capture.RectangleAnchor != _cellBlockAnchor || capture.RectangleFocus != _cellBlockFocus
            || capture.SelectedText != SelectedText || !SameClipboardCaret(capture.Caret, CaptureTextCaretState())
            || capture.NoteCaret != _nativeNoteCaret || capture.NoteAnchor != _nativeNoteAnchor) return false;
        return capture.Paragraphs.All(item => (item.Note?.IsCurrent ?? item.Owner?.CanFormat ?? false)
            && item.Source.StyleId == item.Style && item.Source.Formatting == item.Formatting && item.Source.MarkFormatting == item.Mark
            && item.Source.BookmarkBoundaries.SequenceEqual(item.Bookmarks) && item.Source.BookmarkNames.SequenceEqual(item.BookmarkNames)
            && item.Source.Runs.Count == item.Runs.Length && item.Source.Runs.Select((run, index) =>
                ReferenceEquals(run, item.Runs[index].Source) && item.Runs[index].IsCurrent).All(value => value));
    }

    private static bool HasNamedStyleTextSelection(NamedStyleCapture capture) =>
        capture.SelectedText.Length > 0 || capture.Ranges.Any(range => range.EndOffset > range.StartOffset);

    private NamedStyleApplicationPlan? PlanNamedStyleWithoutSourceWrites(NamedStyleCapture capture, string styleId)
    {
        // Missing built-ins can be inspected without seeding the canonical catalog. In particular,
        // a refused protected/tracked-note action must not become an unreported catalog mutation.
        var planning = NamedStyleCatalogDeltaCommand.PlanningDocument(CommandSourceDocument);
        BuiltInStyles.EnsureSeeded(planning, styleId);
        return NamedStyleApplicationPlanner.Resolve(planning, styleId,
            HasNamedStyleTextSelection(capture));
    }

    public bool CanApplyNamedStyle(NamedStyleTarget target, string styleId)
    {
        if (string.IsNullOrWhiteSpace(styleId) || !IsNamedStyleTargetCurrent(target)
            || target.Capture is not NamedStyleCapture capture || HasLiveNoteBinding && TrackChangesEnabled) return false;
        var plan = PlanNamedStyleWithoutSourceWrites(capture, styleId);
        if (plan is null) return false;
        if (plan.Kind == NamedStyleApplicationKind.Paragraph)
            return capture.Paragraphs.Length > 0 && capture.Paragraphs.All(item => item.Note is { } note
                ? new NoteParagraphStyleCommand(note, plan.EffectiveStyle.Id).IsAvailable : item.Owner?.CanApplyLinkedStyle(plan.EffectiveStyle.Id) == true);
        if (capture.Font is not { } font || !FontTargetIsValid(font)) return false;
        if (font.Shape is not null) return true; // retains the existing shape-text formatting adapter
        if (!font.Collapsed && capture.Ranges.All(range => range.EndOffset <= range.StartOffset)) return false;
        return capture.Ranges.All(range => capture.Paragraphs.FirstOrDefault(item => ReferenceEquals(item.Source, range.Paragraph)) is { } item
            && (item.Note is not { } note || NoteLiteralEditPlanner.PrepareNamedStyle(note, range.StartOffset,
                range.EndOffset, plan.EffectiveStyle.Id, plan.EffectiveStyle.Run) is not null));
    }

    public string? ApplyNamedStyle(NamedStyleTarget target, string styleId)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!CanApplyNamedStyle(target, styleId) || target.Capture is not NamedStyleCapture capture) return null;
        var hasText = HasNamedStyleTextSelection(capture);
        var plan = PlanNamedStyleWithoutSourceWrites(capture, styleId);
        if (plan is null) return null;
        if (plan.Kind == NamedStyleApplicationKind.Paragraph)
        {
            if (capture.Paragraphs.Length == 0) return null;
            if (capture.Paragraphs.Any(item => item.Note is { } note
                    && !new NoteParagraphStyleCommand(note, plan.EffectiveStyle.Id).IsAvailable)) return null;
            var commands = capture.Paragraphs.Select(item => item.Note is { } note
                ? (IDocumentCommand)new NoteParagraphStyleCommand(note, plan.EffectiveStyle.Id)
                : new SourceBoundParagraphFormattingCommand(item.Owner!, item.Source.Formatting, plan.EffectiveStyle.Id)).ToArray();
            ExecuteNamedStyleEdits(styleId, commands, "Apply Style");
            return plan.RequestedStyleId;
        }
        // Tracked note style IDs have no accepted revision representation in this bounded adapter.
        // CanApplyNamedStyle conservatively refuses both paragraph and character operations.
        if (capture.Font is not { } font || !FontTargetIsValid(font)) return null;
        if (!hasText || font.Owner == FontOwner.Shape)
        {
            // Collapsed formatting is a pending native insertion value, not an accepted catalog
            // mutation. A definition is needed only once an actual source style link is authored.
            _executingFontTarget = font;
            try { ApplyTargetRunFormatting(formatting => NamedStyleApplicationPlanner.OverlayCharacterStyle(formatting, plan.EffectiveStyle.Run)); }
            finally { _executingFontTarget = null; }
            if (!hasText)
                SetPendingNamedStyle(target, capture, font, plan.EffectiveStyle.Id,
                    _pendingFontFormatting?.Formatting ?? _pendingRunFmt ?? FontCaretFormatting(font));
            return plan.RequestedStyleId;
        }
        if (font.Owner == FontOwner.Body && !HasLiveNoteBinding)
        {
            // Preserve the shipping body's tracked-formatting/revision policy. Only the acquisition
            // coordinates change: these are mapped raw ranges, never a native display offset.
            var ranges = capture.Ranges.Select(range =>
            {
                var owner = capture.Paragraphs.Single(item => ReferenceEquals(item.Source, range.Paragraph)).Owner!;
                return new DocumentTextRange(new(owner.Ordinal, range.StartOffset), new(owner.Ordinal, range.EndOffset));
            }).ToArray();
            NamedStyleApplicationResult? result = null;
            RunTextGesture("Apply Character Style", () =>
            {
                _bus.Execute(new NamedStyleCatalogDeltaCommand(CommandSourceDocument, styleId));
                result = _editingSession.ApplyNamedStyle(styleId,
                    new(ranges, capture.Paragraphs.Select(item => item.Owner!.Ordinal).ToArray(), true, true));
            });
            return result?.RequestedStyleId;
        }
        var edits = new List<IDocumentCommand>();
        foreach (var range in capture.Ranges)
        {
            var paragraph = capture.Paragraphs.SingleOrDefault(item => ReferenceEquals(item.Source, range.Paragraph));
            if (paragraph is null) return null;
            if (paragraph.Note is { } address)
            {
                var command = NoteLiteralEditPlanner.PrepareNamedStyle(address, range.StartOffset, range.EndOffset,
                    plan.EffectiveStyle.Id, plan.EffectiveStyle.Run);
                if (command is null) return null;
                edits.Add(command);
            }
            else
            {
                var span = font.Spans.SingleOrDefault(item => ReferenceEquals(item.Paragraph, range.Paragraph));
                if (span is null) return null;
                var payload = new NamedStyleRangeEdit(range.StartOffset, range.EndOffset, plan.EffectiveStyle.Id, plan.EffectiveStyle.Run);
                var command = span.Command(payload.Apply);
                edits.Add(command is SourceBoundParagraphRunEditCommand ? command
                    : new ParagraphOwnerGuardedFontCommand(_doc, paragraph.Owner!, command));
            }
        }
        if (edits.Count == 0) return null;
        ExecuteNamedStyleEdits(styleId, edits, "Apply Character Style");
        return plan.RequestedStyleId;
    }

    private void ExecuteNamedStyleEdits(string styleId, IReadOnlyList<IDocumentCommand> edits, string label)
    {
        // Note catalog/content are one typed source command. Its own preflight and rollback cover
        // the delta before the outer binding can observe a rejected or retired note operation.
        if (HasLiveNoteBinding)
        {
            var owner = CurrentNoteInputOwner() ?? throw new InvalidOperationException("The original note binding is retired.");
            var command = new NoteNamedStyleApplicationCommand(owner, styleId, edits);
            RunTextGesture(label, () => _bus.Execute(command));
        }
        else RunTextGesture(label, () =>
        {
            _bus.Execute(new NamedStyleCatalogDeltaCommand(CommandSourceDocument, styleId));
            DocumentUndoGroupExecutor.Execute(_bus, edits, label);
        });
    }

    internal void PreviewParagraphStyle(string styleId, NamedStyleTarget target)
    {
        if (!CanApplyNamedStyle(target, styleId)) return;
        if (_hasOpenDocumentBinding) PreviewParagraphOnDrawingSurface(styleId, target);
        else PreviewParagraphStyle(styleId);
    }

    internal bool CommitParagraphStylePreview(string styleId, NamedStyleTarget target)
    {
        if (!CanApplyNamedStyle(target, styleId)) { CancelParagraphStylePreview(); return false; }
        if (_hasOpenDocumentBinding)
        {
            if (!TakeDrawingPreviewTarget(DrawingPreviewFamily.Paragraph, out var saved)
                || saved is NamedStyleTarget captured && !ReferenceEquals(captured, target)) return false;
            return ApplyNamedStyle(target, styleId) is not null;
        }
        CancelParagraphStylePreview();
        return ApplyNamedStyle(target, styleId) is not null;
    }

    private sealed class NamedStyleRangeEdit(int from, int to, string styleId, RunFormatting style)
    {
        public void Apply(Paragraph paragraph)
        {
            var clone = DocumentModelCloner.CloneParagraphTextRange(paragraph, from, to, RevisionClonePolicy.Preserve,
                formatting => NamedStyleApplicationPlanner.OverlayCharacterStyle(formatting, style), preserveUnselectedText: true);
            var offset = 0;
            foreach (var run in clone.Runs)
            {
                var end = offset + run.Text.Length;
                if (Math.Min(to, end) > Math.Max(from, offset)) run.StyleId = styleId;
                offset = end;
            }
            paragraph.Runs.Clear(); paragraph.Runs.AddRange(clone.Runs);
            paragraph.BookmarkBoundaries.Clear(); paragraph.BookmarkBoundaries.AddRange(clone.BookmarkBoundaries);
        }
    }
    private sealed record NamedStyleDrawingBaseline(string? Style, Run[] Runs);
    private readonly Dictionary<Paragraph, NamedStyleDrawingBaseline> _namedStyleDrawingBaselines =
        new(ReferenceEqualityComparer.Instance);

    private static bool ApplyNamedStyleOnDrawingClone(DocumentView surface, DrawingPreviewPolicyMap mapping,
        NamedStyleTarget target, string styleId)
    {
        if (target.Capture is not NamedStyleCapture capture) return false;
        BuiltInStyles.EnsureSeeded(surface._doc, styleId);
        var plan = NamedStyleApplicationPlanner.Resolve(surface._doc, styleId,
            HasNamedStyleTextSelection(capture));
        if (plan is null || capture.Paragraphs.Length == 0) return false;
        var counterparts = capture.Paragraphs.Select(item => mapping.ParagraphCounterpart(item.Source)).ToArray();
        if (counterparts.Any(paragraph => paragraph is null)) return false;
        foreach (var paragraph in counterparts.Cast<Paragraph>())
        {
            if (!surface._namedStyleDrawingBaselines.TryGetValue(paragraph, out var baseline))
                surface._namedStyleDrawingBaselines.Add(paragraph, baseline = new(paragraph.StyleId, paragraph.Runs.ToArray()));
            paragraph.StyleId = baseline.Style;
            paragraph.Runs.Clear(); paragraph.Runs.AddRange(baseline.Runs);
        }
        if (plan.Kind == NamedStyleApplicationKind.Paragraph)
            foreach (var paragraph in counterparts.Cast<Paragraph>()) paragraph.StyleId = plan.EffectiveStyle.Id;
        else
        {
            if (capture.Ranges.Length == 0) return false;
            foreach (var range in capture.Ranges)
            {
                if (mapping.ParagraphCounterpart(range.Paragraph) is not { } paragraph) return false;
                new NamedStyleRangeEdit(range.StartOffset, range.EndOffset, plan.EffectiveStyle.Id,
                    plan.EffectiveStyle.Run).Apply(paragraph);
            }
        }
        return true;
    }

}
