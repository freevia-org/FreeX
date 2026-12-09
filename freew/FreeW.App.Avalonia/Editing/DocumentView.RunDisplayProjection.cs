using System.Text;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record NoteDraftDisplayContext(TextDocument Document, NoteReferenceMarkKind Kind, string Number);
    private NoteDraftDisplayContext? _noteDraftDisplayContext;
    private DocumentView? _liveNoteOwnerEditor;
    private TextDocument? _liveNoteOwnerDocument;
    private int? _liveNoteId;
    private bool _liveNoteIsFootnote;
    private DocumentView? _sharedDocumentOwnerEditor;
    private TextDocument? _sharedDocumentOwnerDocument;

    private bool HasLiveNoteBinding => _liveNoteOwnerEditor is not null
        || _hasOpenDocumentBinding && _liveNoteId is not null;
    private bool HasBoundHistory => HasLiveNoteBinding || _sharedDocumentOwnerEditor is not null || _hasOpenDocumentBinding;
    private bool IsBoundHistoryCurrent => HasLiveNoteBinding ? IsLiveNoteBindingCurrent : IsSharedDocumentBindingCurrent;
    private DocumentView? CommandOwnerEditor => _liveNoteOwnerEditor ?? _sharedDocumentOwnerEditor;
    internal bool IsLiveNoteEditor => HasLiveNoteBinding;
    internal bool SharesHistoryAuthority(DocumentView other) =>
        ReferenceEquals(_bus.HistoryAuthority, other._bus.HistoryAuthority);
    internal bool IsLiveNoteBindingCurrent => _hasOpenDocumentBinding
        ? _documentViewLease?.IsCurrent == true && _bus.IsNoteBindingCurrent
        : _liveNoteOwnerEditor is { } owner
            && ReferenceEquals(owner.Document, _liveNoteOwnerDocument) && _bus.IsNoteBindingCurrent;
    internal bool IsSharedDocumentBindingCurrent => _hasOpenDocumentBinding
        ? _documentViewLease?.IsCurrent == true && _bus.IsDocumentBindingCurrent
        : _sharedDocumentOwnerEditor is { } owner
            && ReferenceEquals(owner.Document, _sharedDocumentOwnerDocument)
            && ReferenceEquals(_doc, _sharedDocumentOwnerDocument) && _bus.IsDocumentBindingCurrent;

    internal void LoadSharedDocument(DocumentView owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (ReferenceEquals(owner, this)) throw new ArgumentException("A shared view requires a separate owning editor.", nameof(owner));
        if (owner._hasOpenDocumentBinding)
        {
            if (owner._openDocumentSession is not { } session || owner._documentViewLease?.IsCurrent != true || owner.HasLiveNoteBinding)
                throw new InvalidOperationException("The canonical body attachment is no longer current.");
            AttachDocument(session);
            return;
        }
        if (ReferenceEquals(owner, _sharedDocumentOwnerEditor) && IsSharedDocumentBindingCurrent) return;
        LoadDocumentCore(owner.Document, () => _editingSession.BindSharedDocument(owner._editingSession),
            liveNoteOwner: null, sharedDocumentOwner: owner);
    }

    internal void DetachSharedDocument()
    {
        if (_hasOpenDocumentBinding)
        {
            if (!HasLiveNoteBinding) ReleaseOpenDocumentAttachment(replacingBinding: false);
            return;
        }
        if (_sharedDocumentOwnerEditor is null) return;
        _activeContextMenu?.Close();
        _bus.DetachBinding();
    }

    internal void LoadLiveNoteDocument(TextDocument document, DocumentView owner, int id, bool footnote, string displayNumber)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(displayNumber);
        if (ReferenceEquals(owner, this)) throw new ArgumentException("A note editor requires a separate owning editor.", nameof(owner));
        if (owner._hasOpenDocumentBinding)
        {
            if (owner._openDocumentSession is not { } session || owner._documentViewLease?.IsCurrent != true)
                throw new InvalidOperationException("The canonical note host is no longer current.");
            AttachNoteDocument(document, session, id, footnote, displayNumber);
            _revisionAuthorContext.Source = owner._revisionAuthorContext; // data only, no renderer callback
            return;
        }
        var fresh = !ReferenceEquals(document, _doc) || !ReferenceEquals(owner, _liveNoteOwnerEditor)
            || _liveNoteId != id || _liveNoteIsFootnote != footnote || !IsLiveNoteBindingCurrent;
        if (fresh)
            LoadDocumentCore(document, () =>
            {
                _editingSession.BindNoteDocument(document, owner._editingSession, id, footnote);
                _liveNoteId = id;
                _liveNoteIsFootnote = footnote;
            }, owner);
        SetNoteDisplayContext(document, footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote, displayNumber, fresh);
        if (fresh) InitializeLiveNoteCaret(document, footnote);
    }

    private void InitializeLiveNoteCaret(TextDocument document, bool footnote)
    {
        if (document.Blocks.FirstOrDefault() is Table recursive && IsRecursiveNoteTable(recursive)) PlaceInitialRecursiveNoteCaret();
        else if (document.Blocks.FirstOrDefault() is Table table && table.Rows.FirstOrDefault()?.Cells.FirstOrDefault() is { NestedTables.Count: 0 } cell
            && cell.Paragraphs.FirstOrDefault() is { } paragraph)
            PlaceInitialNoteCellCaret(paragraph, footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote);
    }

    internal void DetachLiveNoteDocument()
    {
        if (!HasLiveNoteBinding) return;
        _activeContextMenu?.Close();
        ClearNativeNoteCaret();
        if (_hasOpenDocumentBinding) ReleaseOpenDocumentAttachment(replacingBinding: false);
        else _bus.DetachNoteBinding();
    }

    private void ClampLiveNoteCaret()
    {
        // A notification is not a new user acquisition of paragraph ownership.
        if (_nativeNoteCaret is { } note)
        {
            if (NativeNoteTargetIsCurrent(note.Target))
                _nativeNoteCaret = note with { Offset = Math.Clamp(note.Offset, 0, KeyboardParagraphText(NoteKeyboardParagraph(note.Target)).Length) };
            return;
        }
        if (_cellCaret is { } cell && GetCellParagraph(cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx) is { } paragraph)
        {
            var text = KeyboardParagraphText(new(paragraph, cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx));
            var offset = Math.Clamp(cell.Offset, 0, text.Length);
            if (SplitsDisplaySelectionSurrogate(text, offset)) offset--;
            _cellCaret = cell with { Offset = offset };
            if (_cellAnchor is { } cellAnchor && cellAnchor.TableBlock == cell.TableBlock && cellAnchor.Row == cell.Row && cellAnchor.Col == cell.Col && cellAnchor.ParaIdx == cell.ParaIdx)
            {
                var anchorOffset = Math.Clamp(cellAnchor.Offset, 0, text.Length);
                if (SplitsDisplaySelectionSurrogate(text, anchorOffset)) anchorOffset--;
                _cellAnchor = cellAnchor with { Offset = anchorOffset };
            }
            return;
        }
        DocPosition Clamp(DocPosition position)
        {
            var block = Math.Clamp(position.Block, 0, Math.Max(0, _doc.Blocks.Count - 1));
            var text = block < _doc.Blocks.Count && _doc.Blocks[block] is Paragraph paragraph
                ? KeyboardParagraphText(new(paragraph, block)) : string.Empty;
            var offset = Math.Clamp(position.Offset, 0, text.Length);
            if (SplitsDisplaySelectionSurrogate(text, offset)) offset--;
            return new DocPosition(block, offset);
        }
        var caret = Clamp(_caret);
        var anchor = _selectionAnchor is { } previous ? Clamp(previous) : (DocPosition?)null;
        if (caret == _caret && anchor == _selectionAnchor) return;
        _caret = caret;
        _selectionAnchor = anchor;
        _bodyCaretAffinity = null;
        _pendingBodyHitAffinity = null;
    }

    /// <summary>Loads the normal notes-pane draft with display-only numbering from its owning editor.</summary>
    internal void LoadNoteDraftDocument(TextDocument document, NoteReferenceMarkKind kind, string displayNumber)
    {
        ArgumentNullException.ThrowIfNull(displayNumber);
        // A state-only pane render may retain the same draft. Refresh its display context without
        // replacing that editor's selection, pending formatting, or command history.
        var freshDraft = !ReferenceEquals(document, _doc);
        if (freshDraft) LoadDocument(document);
        SetNoteDisplayContext(document, kind, displayNumber, freshDraft);
    }

    private void SetNoteDisplayContext(TextDocument document, NoteReferenceMarkKind kind, string displayNumber, bool freshDraft)
    {
        var context = new NoteDraftDisplayContext(document, kind, displayNumber);
        if (_noteDraftDisplayContext == context) return;
        _noteDraftDisplayContext = context;
        ClearBodyTextLines();
        ClearCellTextLayouts();
        // Opening a note starts text entry after its authored leading reference, not before it.
        // Do this only for a fresh wrapper's actual first run; state-only renders, later-paragraph
        // markers, and markers following ordinary text must not move an existing caret/selection.
        if (freshDraft && CurrentParagraph() is { } first && first.Runs.FirstOrDefault() is { } leading
            && leading.NoteReferenceMark == kind && leading.Text.Length == 0)
        {
            var display = ResolveRunDisplayProjection(first, leading, 0, _caret.Block, isTableCell: false);
            if (!display.IsHidden && display.DisplayText.Length > 0)
            {
                _caret = _caret with { Offset = display.DisplayText.Length };
                _selectionAnchor = _caret;
                CaretMoved?.Invoke();
            }
        }
        InvalidateLayoutAndVisual();
    }

    private bool TryPasteNoteLiteralParagraph(TextDocument payload, out bool pasted)
    {
        pasted = false;
        if (HasLiveNoteBinding && CurrentNoteOwner() is { IsOrdered: true })
            return TryPasteOrderedNoteLiteral(payload, out pasted);
        if (_noteDraftDisplayContext is not { } note || !ReferenceEquals(note.Document, _doc)) return false;
        if (payload is null || IsEditingLocked || TrackChangesEnabled || _cellCaret is not null || _hfCaret is not null
            || _shapeCaret is not null || _selectedFloating is not null || _selectedInlineObject is not null
            || SelectedCellRange is not null || CurrentParagraph() is not { } source
            || source.BlockContentControl is not null || source.BlockCustomXml is not null || source.SectionBreak is not null
            || source.DropCap is not null || source.PreservedNumbering is not null || source.ParagraphFormatRevision is not null
            || source.MarkRevision != RevisionKind.None || source.SpanningFieldStart is not null
            || source.SpanningFieldOwner is not null || source.EndsSpanningField
            || source.BookmarkBoundaries.Any(boundary => boundary.OwnerControl is not null)
            || !source.Runs.All(run => SupportsNoteDraftSplitRun(run, note.Kind))
            || !DocumentNoteClipboardPastePlanner.TryGetLiteralParagraph(payload, _doc, source, out var incoming))
            return true;

        var selection = NormalizedSelection();
        var start = selection?.Start ?? _caret; var end = selection?.End ?? _caret;
        if (start.Block != end.Block || start.Block != _caret.Block) return true;
        var address = new KeyboardParagraph(source, start.Block);
        var insertions = DocumentModelCloner.CloneParagraph(incoming!, RevisionClonePolicy.Preserve).Runs.ToArray();
        var edited = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        int sourceStart;
        if (selection is not null)
        {
            var display = DocumentDisplaySelectionPlanner.Plan(BuildDisplaySelectionSpans(address), start.Offset, end.Offset);
            if (!display.CanMutate || display.WholeAtomicRuns.Count > 0
                || !TryGetFindBodySourceRange(start, end, out var range)) return true;
            sourceStart = range.Start.Offset;
            var replacement = StoryParagraphRunEditPlanner.PlanReplace(source, range.Start.Offset, range.End.Offset, insertions);
            if (replacement is null) return true;
            replacement.ApplyTo(edited);
        }
        else
        {
            // Source offset zero cannot express whether the caret is before or after an empty note
            // marker. Retain the actual displayed literal/run boundary used by ordinary insertion.
            var spans = BuildDisplaySelectionSpans(address);
            var text = string.Concat(spans.Select(span => span.DisplayText));
            var offset = start.Offset;
            if (offset < 0 || offset > text.Length || SplitsDisplaySelectionSurrogate(text, offset)) return true;
            DocumentRunDisplaySpan? literal = null;
            var position = 0; var modelOffset = 0; var runBoundary = source.Runs.Count;
            foreach (var span in spans)
            {
                var spanEnd = position + span.DisplayText.Length;
                if (span.DisplayText.Length > 0 && position >= offset && runBoundary == source.Runs.Count)
                    runBoundary = span.SourceRunIndex;
                if (span.IsAtomic && offset > position && offset < spanEnd) return true;
                if (!span.IsAtomic && span.DisplayText.Length > 0 && offset >= position && offset <= spanEnd)
                {
                    var local = offset - position;
                    if (span.DisplayToModelBoundaries is null && span.DisplayText.Length != span.SourceRun.Text.Length) return true;
                    modelOffset = span.DisplayToModelBoundaries?[local] ?? local;
                    if (modelOffset < 0 || modelOffset > span.SourceRun.Text.Length
                        || SplitsDisplaySelectionSurrogate(span.SourceRun.Text, modelOffset)) return true;
                    literal = span;
                    break;
                }
                position = spanEnd;
            }
            sourceStart = literal is null ? source.Runs.Take(runBoundary).Sum(run => run.Text.Length)
                : source.Runs.Take(literal.SourceRunIndex).Sum(run => run.Text.Length) + modelOffset;
            ApplyDisplayInsertion(edited, literal, modelOffset, runBoundary, insertions);
        }
        var planned = _doc.Blocks.ToArray(); planned[start.Block] = edited;
        if (!TryPlanNoteDraftFindCaret(planned, start.Block, sourceStart + insertions.Sum(run => run.Text.Length), out var caret))
            return true;
        ExecuteTextEditWithCaretHistory(new ReplaceBlocksCommand(start.Block, 1, [edited]), () =>
        {
            ClearPendingFontFormatting(); _caret = caret; _selectionAnchor = _caret;
            CaretMoved?.Invoke();
        });
        InvalidateLayoutAndVisual(); Focus(); pasted = true;
        return true;
    }

    private bool TrySplitNoteDraftParagraph()
    {
        if (_noteDraftDisplayContext is not { } note || !ReferenceEquals(note.Document, _doc)
            || CurrentParagraph() is not { } source || !source.Runs.Any(run => run.NoteReferenceMark is not null))
            return false;
        // A recognized but unsupported draft target must not fall through to ordinary body edits.
        // Cross-paragraph selection and structural revisions retain their existing refusals.
        if (IsEditingLocked || TrackChangesEnabled || _cellCaret is not null || _hfCaret is not null
            || _shapeCaret is not null || _selectedFloating is not null || _selectedInlineObject is not null
            || SelectedCellRange is not null || source.BlockContentControl is not null
            || source.DropCap is not null || source.PreservedNumbering is not null
            || source.ParagraphFormatRevision is not null || source.MarkRevision != RevisionKind.None
            || source.SpanningFieldStart is not null || source.SpanningFieldOwner is not null || source.EndsSpanningField
            || source.BookmarkBoundaries.Any(boundary => boundary.OwnerControl is not null)
            || !source.Runs.All(run => SupportsNoteDraftSplitRun(run, note.Kind)))
            return true;

        var selection = NormalizedSelection();
        var start = selection?.Start ?? _caret; var end = selection?.End ?? _caret;
        if (start.Block != end.Block || start.Block != _caret.Block) return true;
        var startOffset = NoteDraftSourceOffset(source, start.Block, start.Offset);
        var endOffset = NoteDraftSourceOffset(source, end.Block, end.Offset);
        if (startOffset is null || endOffset is null || endOffset < startOffset) return true;
        var block = start.Block;
        var remaining = source;
        if (selection is not null)
        {
            var display = DocumentDisplaySelectionPlanner.Plan(
                BuildDisplaySelectionSpans(new(source, block)), start.Offset, end.Offset);
            // This slice replaces selected literal text. Selecting/removing the automatic marker
            // itself needs a separately specified anchor-edit policy, not a zero-length deletion.
            if (!display.CanMutate || display.WholeAtomicRuns.Count > 0) return true;
            var deletion = StoryParagraphRunEditPlanner.PlanReplace(source, startOffset.Value, endOffset.Value, []);
            if (deletion is null) return true;
            remaining = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
            deletion.ApplyTo(remaining);
        }
        if (remaining.PlainText.Length == 0 && remaining.Formatting.ListKind != ListKind.None)
        {
            var listed = DocumentModelCloner.CloneParagraph(remaining, RevisionClonePolicy.Preserve);
            listed.Formatting = remaining.Formatting.ListLevel == 0
                ? remaining.Formatting with { ListKind = ListKind.None, ListLevel = 0 }
                : remaining.Formatting with { ListLevel = remaining.Formatting.ListLevel - 1 };
            ExecuteTextEditWithCaretHistory(new ReplaceBlocksCommand(block, 1, [listed]), () =>
            {
                ClearPendingFontFormatting(); _caret = new DocPosition(block, 0); _selectionAnchor = _caret;
            });
            return true;
        }

        // The canonical planner conserves zero-width runs and authored paragraph marks. It owns
        // source-boundary placement; this does not assert Word's unmeasured zero-marker affinity.
        var split = StoryParagraphRunEditPlanner.PlanSplit(remaining, startOffset.Value);
        if (split is null) return true;
        if (source.StyleId is { } styleId && _doc.Styles.TryGetValue(styleId, out var style)
            && style.NextStyleId is { } nextStyle && _doc.Styles.ContainsKey(nextStyle))
            split[1].StyleId = nextStyle;
        ExecuteTextEditWithCaretHistory(new ReplaceBlocksCommand(block, 1, split), () =>
        {
            ClearPendingFontFormatting(); _caret = new DocPosition(block + 1, 0); _selectionAnchor = _caret;
        });
        return true;
    }

    private static bool SupportsNoteDraftSplitRun(Run run, NoteReferenceMarkKind kind) =>
        run.Control is null && run.Revision == RevisionKind.None && run.MoveRevisionId is null
        && run.CommentId is null && !run.IsCommentReference && !run.IsPageBreak && !run.IsColumnBreak
        && run.FieldKind == RunFieldKind.None && run.ComplexField is null && run.TableFormula is null
        && run.CrossReference is null && run.Citation is null && run.Image is null && run.Equation is null
        && run.Shape is null && run.WordArt is null && run.Chart is null && run.EmbeddedObject is null
        && run.SmartArt is null && run.PreservedDrawing is null && run.PreservedDrawingPreview is null
        && run.DrawingGroup is null && run.Ruby is null && run.SubDocument is null
        && run.FootnoteId is null && run.EndnoteId is null
        && (run.NoteReferenceMark is null || run.NoteReferenceMark == kind && run.Text.Length == 0);

    private int? NoteDraftSourceOffset(Paragraph paragraph, int blockIndex, int displayOffset)
    {
        if (displayOffset < 0) return null;
        var displayStart = 0; var sourceStart = 0;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            var projection = ResolveRunDisplayProjection(paragraph, run, index, blockIndex, isTableCell: false);
            if (projection.IsHidden) return null;
            var displayEnd = displayStart + projection.DisplayText.Length;
            if (displayOffset >= displayStart && displayOffset <= displayEnd)
            {
                var local = displayOffset - displayStart;
                if (SplitsDisplaySelectionSurrogate(projection.DisplayText, local)) return null;
                if (projection.IsAtomic)
                    return local == 0 ? sourceStart : local == projection.DisplayText.Length
                        ? sourceStart + run.Text.Length : null;
                var mapped = projection.DisplayToModelBoundaries?[local]
                    ?? (projection.DisplayText.Length == run.Text.Length ? local : -1);
                return mapped < 0 || mapped > run.Text.Length || SplitsDisplaySelectionSurrogate(run.Text, mapped)
                    ? null : sourceStart + mapped;
            }
            displayStart = displayEnd; sourceStart += run.Text.Length;
        }
        return displayOffset == displayStart ? sourceStart : null;
    }

    private bool HasNoteDraftDisplayContext =>
        _noteDraftDisplayContext is { } note && ReferenceEquals(note.Document, _doc);

    private bool TrySelectAllNoteDraftDisplayText()
    {
        if (HasLiveNoteBinding)
        {
            // Live roots are source-owned projections. Selection uses their resolved display
            // boundaries even when the paragraph contains no typed note reference mark.
            // Unsupported or retired notes consume the request instead of borrowing BODY offsets.
            NoteStoryOwner owner;
            Block[] roots;
            NoteParagraphAddress[] addresses;
            StructuralRevisionSourceWitness[] sources;
            var projection = _doc; var binding = _caretBindingIdentity;
            var session = _editingSession; var bus = _bus;
            int last, length;
            try
            {
                if (!IsLiveNoteBindingCurrent || CurrentNoteOwner() is not { } current) return true;
                owner = current; roots = owner.Roots.ToArray();
                if (roots.Length == 0) return true; // Selecting an empty note never creates content.
                if (roots.Length != _doc.Blocks.Count
                    || roots.Where((root, index) => !ReferenceEquals(root, _doc.Blocks[index])).Any()
                    || roots.Any(root => root is not Paragraph)) return true;
                addresses = roots.Cast<Paragraph>().Select(owner.ParagraphAddress).ToArray();
                sources = roots.Cast<Paragraph>().Select(paragraph => new StructuralRevisionSourceWitness(paragraph)).ToArray();
                if (addresses.Any(address => !address.IsCurrent)) return true;
                last = roots.Length - 1;
                length = KeyboardParagraphText(new((Paragraph)roots[last], last)).Length;
            }
            catch (InvalidOperationException) { return true; }
            ClearNativeNoteCaret();
            // Recheck the captured owner after releasing old pointer capture; it can publish UI callbacks.
            try
            {
                var currentRoots = owner.Roots;
                if (!IsLiveNoteBindingCurrent || !ReferenceEquals(_doc, projection)
                    || !ReferenceEquals(_caretBindingIdentity, binding)
                    || !ReferenceEquals(_editingSession, session) || !ReferenceEquals(_bus, bus)
                    || addresses.Any(address => !address.IsCurrent) || sources.Any(source => !source.IsCurrent)
                    || currentRoots.Count != roots.Length || _doc.Blocks.Count != roots.Length
                    || roots.Where((root, index) => !ReferenceEquals(root, currentRoots[index])
                        || !ReferenceEquals(root, _doc.Blocks[index])).Any()) return true;
            }
            catch (InvalidOperationException) { return true; }
            ClearBodyNestedCaret();
            _selectionAnchor = new(0, 0); _caret = new(last, length);
            _cellCaret = null; _cellAnchor = null; _cellBlockAnchor = null; _cellBlockFocus = null;
            _selectedFloating = null; _selectedInlineObject = null; _selectedFloatingGroupChild = null;
            _selectedFloatingObjects.Clear();
            InvalidateVisual(); CaretMoved?.Invoke();
            return true;
        }
        var lastBlock = _doc.Blocks.Count - 1;
        if (!HasNoteDraftDisplayContext || lastBlock < 0
            || !HasNoteDraftDisplayOffsets(0, lastBlock)
            || _doc.Blocks[lastBlock] is not Paragraph paragraph)
            return false;

        var displayLength = KeyboardParagraphText(new(paragraph, lastBlock)).Length;
        _selectionAnchor = new DocPosition(0, 0);
        _caret = new DocPosition(lastBlock, displayLength);
        _cellCaret = null;
        _cellAnchor = null;
        InvalidateVisual();
        CaretMoved?.Invoke();
        return true;
    }

    private bool HasNoteDraftDisplayOffsets(int firstBlock, int? lastBlock = null)
    {
        if (!HasNoteDraftDisplayContext) return false;
        for (var block = firstBlock; block <= (lastBlock ?? firstBlock); block++)
        {
            if (block < 0 || block >= _doc.Blocks.Count || _doc.Blocks[block] is not Paragraph paragraph)
                continue;
            if (HasNoteDraftDisplayOffsets(paragraph, block)) return true;
        }
        return false;
    }

    private bool HasNoteDraftDisplayOffsets(Paragraph paragraph, int blockIndex)
    {
        if (!HasNoteDraftDisplayContext) return false;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            if (run.NoteReferenceMark is not null
                && ResolveRunDisplayProjection(paragraph, run, index, blockIndex, isTableCell: false)
                    .DisplayText.Length != run.Text.Length)
                return true;
        }
        return false;
    }

    private bool TryGetFindBodySourceRange(DocPosition start, DocPosition end, out DocumentTextRange range)
    {
        range = new(new(start.Block, start.Offset), new(end.Block, end.Offset));
        if (!TryMapBodyFindBoundary(start.Block, start.Offset, sourceToDisplay: false, out var sourceStart)
            || !TryMapBodyFindBoundary(end.Block, end.Offset, sourceToDisplay: false, out var sourceEnd))
            return false;
        range = new(new(start.Block, sourceStart), new(end.Block, sourceEnd));
        return true;
    }

    private bool TryPlanNoteDraftFindCaret(IReadOnlyList<Block> plannedBlocks, int blockIndex,
        int sourceOffset, out DocPosition caret)
    {
        caret = new DocPosition(blockIndex, sourceOffset);
        if (blockIndex < 0 || blockIndex >= plannedBlocks.Count
            || plannedBlocks[blockIndex] is not Paragraph paragraph)
            return false;
        if (!HasNoteDraftDisplayOffsets(paragraph, blockIndex)) return true;
        if (sourceOffset < 0 || sourceOffset > paragraph.PlainText.Length) return false;
        int? candidate = null;
        var sourceStart = 0; var displayStart = 0;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            var projection = ResolveRunDisplayProjection(paragraph, run, index, blockIndex, isTableCell: false);
            if (projection.IsHidden) return false;
            if (!projection.IsAtomic && sourceOffset >= sourceStart && sourceOffset <= sourceStart + run.Text.Length)
            {
                if (!TryLiteralDisplayBoundary(run, projection, sourceOffset - sourceStart, out var local)) return false;
                var point = displayStart + local;
                if (candidate is { } prior && prior != point) return false;
                candidate = point;
            }
            sourceStart += run.Text.Length;
            displayStart += projection.DisplayText.Length;
        }
        // A zero-anchor-only result has no literal caret affinity established by this operation.
        if (candidate is not { } displayOffset) return false;
        caret = new DocPosition(blockIndex, displayOffset);
        return true;
    }

    private bool TryMapNoteDraftFindRange(int blockIndex, int sourceStart, int sourceLength,
        out int displayStart, out int displayEnd)
    {
        displayStart = displayEnd = 0;
        return blockIndex >= 0 && blockIndex < _doc.Blocks.Count && _doc.Blocks[blockIndex] is Paragraph paragraph
            && TryMapNoteDraftFindRange(new KeyboardParagraph(paragraph, blockIndex), sourceStart, sourceLength,
                out displayStart, out displayEnd);
    }

    private bool TryMapNoteDraftFindRange(KeyboardParagraph target, int sourceStart, int sourceLength,
        out int displayStart, out int displayEnd)
    {
        displayStart = displayEnd = 0;
        var paragraph = target.Model;
        if (sourceStart < 0 || sourceLength <= 0 || sourceStart > paragraph.PlainText.Length
            || sourceLength > paragraph.PlainText.Length - sourceStart)
            return false;

        var sourceEnd = sourceStart + sourceLength;
        var runSourceStart = 0; var runDisplayStart = 0; var mappedLength = 0;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            var projection = ResolveRunDisplayProjection(paragraph, run, index, target.BlockIndex, isTableCell: target.RowIndex >= 0);
            if (projection.IsHidden) return false;
            var runSourceEnd = runSourceStart + run.Text.Length;
            var overlapStart = Math.Max(sourceStart, runSourceStart);
            var overlapEnd = Math.Min(sourceEnd, runSourceEnd);
            if (overlapStart < overlapEnd)
            {
                // Source ownership disambiguates a literal boundary beside an empty marker. A
                // displayed atomic run inside the source match must not silently join its selection.
                if (projection.IsAtomic
                    || !TryLiteralDisplayBoundary(run, projection, overlapStart - runSourceStart, out var localStart)
                    || !TryLiteralDisplayBoundary(run, projection, overlapEnd - runSourceStart, out var localEnd))
                    return false;
                var start = runDisplayStart + localStart;
                var end = runDisplayStart + localEnd;
                if (mappedLength == 0) displayStart = start;
                else if (start != displayEnd) return false;
                displayEnd = end;
                mappedLength += overlapEnd - overlapStart;
                if (overlapEnd == sourceEnd) return mappedLength == sourceLength;
            }
            runSourceStart = runSourceEnd;
            runDisplayStart += projection.DisplayText.Length;
        }
        return false;
    }

    private static bool TryLiteralDisplayBoundary(Run run, RunDisplayProjection projection,
        int sourceOffset, out int displayOffset)
    {
        displayOffset = -1;
        if (SplitsDisplaySelectionSurrogate(run.Text, sourceOffset)) return false;
        if (projection.DisplayToModelBoundaries is { } boundaries)
        {
            if (boundaries.Count != projection.DisplayText.Length + 1) return false;
            for (var index = 0; index < boundaries.Count; index++)
            {
                if (boundaries[index] != sourceOffset) continue;
                if (displayOffset >= 0) return false; // No guessed affinity for an ambiguous map.
                displayOffset = index;
            }
        }
        else if (projection.DisplayText.Length == run.Text.Length)
            displayOffset = sourceOffset;
        return displayOffset >= 0 && displayOffset <= projection.DisplayText.Length
            && !SplitsDisplaySelectionSurrogate(projection.DisplayText, displayOffset);
    }

    internal sealed record RunDisplayToken(
        Run SourceRun,
        int SourceRunIndex,
        int DisplayStart,
        string Text,
        RunFormatting Formatting,
        EquationVisualElement? EquationElement = null)
    {
        public int DisplayLength => Text.Length;
    }

    internal sealed record RunDisplayProjection(
        Run SourceRun,
        int SourceRunIndex,
        RunFormatting Formatting,
        string DisplayText,
        bool IsAtomic,
        bool IsHidden,
        IReadOnlyList<int>? DisplayToModelBoundaries,
        IReadOnlyList<RunDisplayToken> Tokens,
        EquationVisualPlan? EquationPlan = null);

    /// <summary>
    /// Resolves one source run without changing caches or capturing render diagnostics. Display offsets
    /// are run-local UTF-16 boundaries; only literal runs expose a map back to source text. The caller
    /// supplies the original source index even when projecting a single-run paragraph adapter.
    /// </summary>
    internal RunDisplayProjection ResolveRunDisplayProjection(
        Paragraph paragraph,
        Run source,
        int sourceRunIndex,
        int blockIndex,
        bool isTableCell)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(sourceRunIndex);

        var formatting = ResolveRunFmt(source, paragraph);
        var atomic = IsDisplaySelectionAtomicRun(source);
        var tokens = new List<RunDisplayToken>();
        var displayLength = 0;
        EquationVisualPlan? equationPlan = null;
        IReadOnlyList<int>? boundaries = null;

        void AddToken(string text, RunFormatting tokenFormatting, EquationVisualElement? equationElement = null,
            bool normalizeCellBreaks = true)
        {
            // Cell layout treats a Windows newline as one hard-break stop. Body offsets retain both
            // UTF-16 code units until body layout and all of its consumers adopt a different policy.
            if (isTableCell && normalizeCellBreaks)
            {
                if (tokens.Count > 0 && tokens[^1].Text.EndsWith('\r') && text.StartsWith('\n'))
                {
                    var previous = tokens[^1];
                    if (previous.Text.Length == 1)
                        tokens.RemoveAt(tokens.Count - 1);
                    else
                        tokens[^1] = previous with { Text = previous.Text[..^1] };
                    displayLength--;
                }
                text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
            }
            if (text.Length == 0)
                return;
            // Ordinary text selects its script face/size before metrics and super/subscript scaling.
            // Equation segments already have the planner's explicit math style; two-dimensional
            // equation elements carry its unscaled base into their own structure layout. Preserve
            // both contracts instead of replacing their font or size with the ordinary CS policy.
            var displayFormatting = tokenFormatting;
            if (source.Equation is null)
                displayFormatting = DocumentRunFormattingResolver.ProjectForScript(tokenFormatting, text);
            tokens.Add(new(source, sourceRunIndex, displayLength, text, displayFormatting, equationElement));
            displayLength += text.Length;
        }

        RunDisplayProjection Result() => new(source, sourceRunIndex, formatting,
            string.Concat(tokens.Select(token => token.Text)), atomic, IsTextHiddenInCurrentView(formatting),
            boundaries, Array.AsReadOnly(tokens.ToArray()), equationPlan);

        // Embedded objects occupy layout space but do not contribute editable text offsets. Floating
        // body drawings likewise belong to the overlay; unsupported cell drawing fallbacks retain
        // their current text until the cell renderer owns their geometry.
        if (source.EmbeddedObject is not null || !isTableCell && IsFloatingDrawingRun(source))
            return Result();

        if (source.Equation is { } equation)
        {
            equationPlan = EquationVisualPlanner.Build(equation);
            foreach (var element in equationPlan.Elements)
            {
                if (element.Kind != EquationVisualElementKind.Segments)
                {
                    // A genuinely two-dimensional element is one display/caret stop. Its geometry is
                    // carried explicitly, never substituted with cached or flattened model text.
                    AddToken("\uFFFC", formatting, element);
                    continue;
                }
                foreach (var segment in element.Segments)
                    AddToken(segment.Text, ApplyEquationVisualStyle(formatting, segment.Style));
            }
            return Result();
        }

        var content = source.Text;
        if (source.NoteReferenceMark is { } reference)
        {
            // Typed note-side marks outside a matching note draft are ignored. They never become
            // body references, authored digits, or an instruction to force superscript formatting.
            content = _noteDraftDisplayContext is { } note && ReferenceEquals(note.Document, _doc)
                && note.Kind == reference ? note.Number : string.Empty;
            atomic = true;
        }
        else if (source.ComplexField is not null)
        {
            var field = BuildBodyComplexFieldDisplayPlan(blockIndex, source);
            content = field.Text;
            if (field.IsFieldCode)
                formatting = formatting with { ColorHex = ComplexFieldDisplayPlanner.FieldCodeColorHex };
        }
        else if (source.FieldKind != RunFieldKind.None)
        {
            content = ResolveSimpleFieldDisplayText(source);
            if (source.FieldCodeVisible)
                formatting = formatting with { ColorHex = ComplexFieldDisplayPlanner.FieldCodeColorHex };
        }
        else if (source.FootnoteId is { } footnoteId)
        {
            content = ResolveNoteBodyMarkDisplayNumber(_doc, footnoteId, isFootnote: true);
            formatting = formatting with { VerticalAlign = VerticalAlign.Superscript };
        }
        else if (source.EndnoteId is { } endnoteId)
        {
            content = ResolveNoteBodyMarkDisplayNumber(_doc, endnoteId, isFootnote: false);
            formatting = formatting with { VerticalAlign = VerticalAlign.Superscript };
        }

        var display = new StringBuilder();
        var mapped = atomic ? null : new List<int> { 0 };
        for (var index = 0; index < content.Length; index++)
        {
            if (isTableCell && content[index] == '\r' && index + 1 < content.Length && content[index + 1] == '\n')
                continue;
            display.Append(DisplayGlyph(new Cell(content[index], formatting, Control: source.Control)));
            mapped?.Add(index + 1);
        }
        if (mapped is not null)
            boundaries = Array.AsReadOnly(mapped.ToArray());
        AddToken(display.ToString(), formatting, normalizeCellBreaks: false);
        return Result();
    }
    // The table renderer and AutoFit share the same resolved tokens and glyph advances. Embedded
    // objects reserve geometry without inventing an editable text stop; equations carry one stop.
    private List<CellWrappedItem> BuildCellDisplayItems(int blockIndex, Paragraph paragraph,
        double maxInner = double.PositiveInfinity, bool forceBold = false, bool captureDiagnostics = false)
    {
        var items = new List<CellWrappedItem>();
        var displayOffset = 0;
        for (var runIndex = 0; runIndex < paragraph.Runs.Count; runIndex++)
        {
            var run = paragraph.Runs[runIndex];
            var projection = ResolveRunDisplayProjection(paragraph, run, runIndex, blockIndex, isTableCell: true);
            if (captureDiagnostics && projection.EquationPlan is { } equationPlan)
                CaptureEquationVisualPlan(equationPlan);
            if (run.EmbeddedObject is { } embeddedObject)
            {
                var plan = EmbeddedObjectVisualPlanner.Build(embeddedObject);
                var width = plan.WidthPt * PxPerPoint;
                var height = plan.HeightPt * PxPerPoint;
                if (width > maxInner)
                {
                    height *= maxInner / width;
                    width = maxInner;
                }
                items.Add(new CellWrappedItem('\0', width, height, false, plan, runIndex,
                    projection.Formatting, displayOffset));
            }
            foreach (var token in projection.Tokens)
            {
                var formatting = forceBold ? token.Formatting with { Bold = true } : token.Formatting;
                var hidden = IsTextHiddenInCurrentView(formatting);
                foreach (var character in token.Text)
                {
                    var isHardBreak = character is '\r' or '\n';
                    var metrics = MeasureBodyTextCell(character, formatting);
                    var width = metrics.Width;
                    var height = metrics.Height;
                    if (token.EquationElement is { } equationElement)
                    {
                        var size = MeasureEquationVisualElement(equationElement, formatting);
                        width = size.Width;
                        height = size.Height;
                    }
                    items.Add(new CellWrappedItem(character, hidden || isHardBreak ? 0 : width,
                        height, hidden, null, runIndex, formatting, displayOffset++,
                        token.EquationElement, run.Control, isHardBreak));
                }
            }
        }
        ApplyTableCharacterSpacing(paragraph, items);
        return items;
    }

}
