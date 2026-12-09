using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    /// <summary>An opaque snapshot of the editor target to which a Font dialog belongs.</summary>
    public sealed class FontFormattingTarget
    {
        internal FontFormattingTarget(DocumentView owner, object stamp, object? target,
            RunFormatting? pendingBody, object? pendingOwned)
        { Owner = owner; Stamp = stamp; Target = target; PendingBody = pendingBody; PendingOwned = pendingOwned; }
        internal DocumentView Owner { get; }
        internal object Stamp { get; }
        internal object? Target { get; }
        internal RunFormatting? PendingBody { get; }
        internal object? PendingOwned { get; }
    }

    private enum FontOwner { Body, Cell, HeaderFooter, Shape, Note, HeaderFooterShape }
    private sealed record FontSpan(Paragraph Paragraph, int Start, int End,
        Func<Paragraph?> Read, Func<Action<Paragraph>, IDocumentCommand> Command, Func<bool> Allowed,
        ParagraphFormattingTarget? SourceOwner,
        bool IncludesMark = false);
    private sealed record FontTarget(FontOwner Owner, TextDocument Document, object Key,
        IReadOnlyList<FontSpan> Spans, bool Collapsed, Paragraph? CaretParagraph = null, int CaretOffset = 0,
        IReadOnlyList<DocumentTextRange>? BodyRanges = null,
        (int Block, int Run, Shape Shape, int[] Path, int StartParagraph, int Start, int EndParagraph, int End)? Shape = null,
        NativeNoteFontRange? Note = null, HeaderFooterFontRange? HeaderFooterShape = null,
        HeaderFooterFontInsertion? HeaderFooterInsertion = null);
    private sealed record HeaderFooterFontRange(HeaderFooterShapeCaretState Start, HeaderFooterShapeCaretState End,
        DocumentEditingSession Session, ShapeCharacterFormattingPreparation Preparation,
        HeaderFooterShapeClipboardWitness Witness);
    private sealed record HeaderFooterFontInsertion(HeaderFooterShapeCaretState Caret,
        StoryParagraphRangePoint Point, DocumentEditingSession Session, DocumentCommandBus Commands,
        object Binding, long Generation, HeaderFooterShapeClipboardWitness Witness);
    // Transient setters are collected only while the accepted Font plan is being evaluated.
    // The shared command receives values from one folded edit; no collector/view enters history.
    private sealed class HeaderFooterFontEdits
    {
        internal readonly List<(Func<RunFormatting, RunFormatting> Apply, bool ClosedSetter)> Edits = [];
        internal CharacterStyleUpdate StyleUpdate;
        internal bool Refused;
        internal bool TryQuery(RunFormatting value, out RunFormatting result)
        {
            result = value;
            if (Edits.Any(edit => !edit.ClosedSetter)) return false;
            foreach (var edit in Edits) result = edit.Apply(result);
            return true;
        }
    }
    private HeaderFooterFontEdits? _headerFooterFontEdits;
    private bool _closedFontDialogStep;

    // Only the dialog's value-based command switch enters this scope. Arbitrary public raw Funcs
    // are deferred to shared Apply and are never invoked for an intermediate toggle query.
    internal void ExecuteFontDialogStep(Action apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        var previous = _closedFontDialogStep;
        _closedFontDialogStep = true;
        try { apply(); }
        finally { _closedFontDialogStep = previous; }
    }
    private enum PendingCharacterStylePolicy { PreserveSourceStyle, SuppressInferredStyle }
    private sealed record PendingFontFormatting(FontTarget Target, RunFormatting Formatting, TextCaretState Caret,
        PendingCharacterStylePolicy StylePolicy);
    private FontTarget? _executingFontTarget;
    private PendingFontFormatting? _pendingFontFormatting;

    internal bool CanOpenFontDialogForCurrentTextTarget()
    {
        // Drawing-object selection can retain a body caret. Only actual shape-text editing owns
        // text formatting; selecting the enclosing object must not retarget that stale body caret.
        if (!HasHeaderFooterShapeCaretDomain && _shapeCaret is null && (_selectedInlineObject is not null || _selectedFloating is not null
            || _selectedFloatingGroupChild is not null || _selectedFloatingObjects.Count > 0))
            return false;
        try
        {
            // Ribbon/host availability is polled repeatedly. Keep it model-only; complete raw,
            // catalog and embedded-font witnesses belong to execution/dialog capture below.
            if (HasHeaderFooterShapeCaretDomain)
                return TryHeaderFooterFontInsertionPoint(out _, out _)
                    || CaptureHeaderFooterFontPreparation(out _, out _) is not null;
            return ResolveFontTarget() is { } target && FontTargetIsValid(target);
        }
        catch (HeaderFooterIntegrityException)
        {
            // Availability refuses an invalid story owner; capture/edit contracts keep reporting it.
            return false;
        }
    }

    internal bool CanClearFormattingForCurrentTextTarget() => CanOpenFontDialogForCurrentTextTarget()
        && (!HasHeaderFooterShapeCaretDomain || !TryHeaderFooterFontInsertionPoint(out _, out _));

    internal FontFormattingTarget? CaptureClearFormattingTarget() =>
        CanClearFormattingForCurrentTextTarget() ? CaptureFontFormattingTarget() : null;

    internal void ExecuteClearFormatting(FontFormattingTarget captured) =>
        TryExecuteFontFormatting(captured, "Character Formatting", ClearFormatting);

    public FontFormattingTarget CaptureFontFormattingTarget()
    {
        var target = ResolveFontTarget(); // Canonicalize story owners before capturing the caret stamp.
        return new(this, CaptureClipboardSelectionStamp(), target, _pendingRunFmt, _pendingFontFormatting);
    }

    /// <summary>Validates once before group side effects, then binds every formatting step to that owner.</summary>
    public bool TryExecuteFontFormatting(FontFormattingTarget captured, string label, Action applyPlan)
    {
        ArgumentNullException.ThrowIfNull(captured);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentNullException.ThrowIfNull(applyPlan);
        if (_executingFontTarget is not null || !ReferenceEquals(captured.Owner, this)
            || !MatchesClipboardSelectionStamp(captured.Stamp)
            || captured.PendingBody != _pendingRunFmt || !ReferenceEquals(captured.PendingOwned, _pendingFontFormatting)
            || captured.Target is not FontTarget target || !FontTargetIsValid(target)) return false;
        if (target.HeaderFooterInsertion is not null)
        {
            var previous = _pendingFontFormatting;
            try
            {
                _executingFontTarget = target;
                applyPlan();
                if (FontTargetIsValid(target)) return true;
                if (_pendingFontFormatting?.Target == target) _pendingFontFormatting = previous;
                return false;
            }
            catch
            {
                if (_pendingFontFormatting?.Target == target) _pendingFontFormatting = previous;
                throw;
            }
            finally { _executingFontTarget = null; }
        }
        if (target.HeaderFooterShape is not null)
            return TryExecuteHeaderFooterFontPlan(target, label, applyPlan);
        var pendingBody = _pendingRunFmt;
        var pendingOwned = _pendingFontFormatting;
        try
        {
            return RunTextGesture(label, () =>
            {
                _executingFontTarget = target;
                BeginFontUndoGroup();
                try
                {
                    applyPlan();
                    CommitFontUndoGroup(label);
                    return true;
                }
                catch (Exception error)
                {
                    var failures = _bus.IsUndoGroupOpen ? _bus.RollbackUndoGroup() : [];
                    if (failures.Count > 0) throw new AggregateException(new[] { error }.Concat(failures));
                    throw;
                }
                finally { _executingFontTarget = null; }
            });
        }
        catch { _pendingRunFmt = pendingBody; _pendingFontFormatting = pendingOwned; throw; }
    }

    private FontTarget? ResolveFontTarget()
    {
        if (HasHeaderFooterShapeCaretDomain) return ResolveHeaderFooterFontTarget();
        if (IsEditingLocked) return null;
        // A live projected note owns its selection even without a recursive native-note caret.
        // Its literal/address checks must decide refusal before any retained BODY cue or caret.
        if (HasLiveNoteBinding || HasNativeNoteCaret) return ResolveNativeNoteFontTarget();
        if (CurrentFindNestedCueIsActive()) return null;
        if (_bodyNestedCaret is { } nested)
        {
            if (_bodySelectionWitness is { } observed && !BodySelectionWitnessCurrent(observed)) return null;
            if (TryGetBodySelection(out var selection))
            {
                if (!TryBodySelectionFormattingRanges(out var ranges)) return null;
                var spans = ranges.Select((range, index) =>
                {
                    var rangeOwner = selection.Paragraphs[index].Target; var rangeAddress = BodyNestedKeyboardParagraph(rangeOwner);
                    return new FontSpan(rangeOwner.Source, range.StartOffset, range.EndOffset,
                        () => BodySelectionWitnessCurrent(selection) && BodyNestedCurrent(rangeOwner) ? rangeOwner.Source : null,
                        edit => CreateDisplayRunEditCommand(rangeAddress, edit),
                        () => BodySelectionWitnessCurrent(selection) && rangeOwner.Owner.CanFormat
                            && FontParagraphRangeIsEditable(rangeOwner.Source, range.StartOffset, range.EndOffset),
                        rangeOwner.Owner, range.IncludesParagraphMark);
                }).ToArray();
                return new(FontOwner.Cell, _doc, selection, spans, false, nested.Target.Source);
            }
            var owner = nested.Target;
            if (!BodyNestedCurrent(owner) || !owner.Owner.CanFormat) return null;
            var anchor = _bodyNestedAnchor?.Offset ?? nested.Offset;
            if (_bodyNestedAnchor is { } bodyAnchor && (!BodyNestedCurrent(bodyAnchor.Target)
                || !ReferenceEquals(bodyAnchor.Target.Source, owner.Source))) return null;
            var address = BodyNestedKeyboardParagraph(owner);
            if (!TryMapCellFindBoundary(address, Math.Min(anchor, nested.Offset), false, out var from)
                || !TryMapCellFindBoundary(address, Math.Max(anchor, nested.Offset), false, out var to)) return null;
            FontSpan span = new(owner.Source, from, to,
                () => BodyNestedCurrent(owner) ? owner.Source : null,
                edit => CreateDisplayRunEditCommand(address, edit),
                () => BodyNestedCurrent(owner) && owner.Owner.CanFormat && FontParagraphRangeIsEditable(owner.Source, from, to),
                owner.Owner);
            return new(FontOwner.Cell, _doc, (owner.Source, nested.Offset), [span], from == to, owner.Source, from);
        }
        if (_shapeCaret is { } shapeCaret)
        {
            var path = _activeShapeTextChildPath?.ToArray() ?? [];
            if (!TryGetShapeTextTarget(shapeCaret.BlockIndex, shapeCaret.RunIndex, path, out _, out var shape)) return null;
            var selection = CurrentShapeTextSelection ?? (Start: shapeCaret, End: shapeCaret);
            if (!IsValidShapeTextSelection(shape, selection, shapeCaret.BlockIndex, shapeCaret.RunIndex)) return null;
            var start = ShapeTextOffset(shape, selection.Start); var end = ShapeTextOffset(shape, selection.End);
            var collapsed = CurrentShapeTextSelection is null;
            var paragraph = shape.TextParagraphs[shapeCaret.TextParagraphIndex];
            return new(FontOwner.Shape, _doc, (shape, shapeCaret.TextParagraphIndex, ShapeTextOffset(shape, shapeCaret)),
                [], collapsed, paragraph, ShapeTextOffset(shape, shapeCaret), Shape:
                (shapeCaret.BlockIndex, shapeCaret.RunIndex, shape, path, selection.Start.TextParagraphIndex,
                 start, selection.End.TextParagraphIndex, end));
        }
        if (_hfCaret is { } hfCaret)
        {
            if (IsReadOnlyHeaderFooterCaret) return null;
            ResolveOrderedHfSelectionOwners();
            hfCaret = _hfCaret!.Value;
            if (GetHfParagraph(hfCaret.Target) is not { } paragraph) return null;
            var selection = NormalizedHfSelection();
            var first = selection?.Start.ParagraphIndex ?? hfCaret.Target.ParaIdx;
            var last = selection?.End.ParagraphIndex ?? first;
            var spans = new List<FontSpan>();
            for (var index = first; index <= last; index++)
            {
                var address = HfTargetAt(hfCaret.Target, index);
                if (GetHfParagraph(address) is not { } source) return null;
                var from = index == first ? selection?.Start.Offset ?? hfCaret.Offset : 0;
                var to = index == last ? selection?.End.Offset ?? hfCaret.Offset : source.PlainText.Length;
                spans.Add(new(source, from, to, () => GetHfParagraph(address),
                    edit => HeaderFooterFontCommand(address, source, edit),
                    () => HfEditIsAllowed(address, from, to, mayRemoveControls: false),
                    IsEmptyHeaderFooterPlaceholder(address) ? null
                        : ParagraphFormattingTarget.ForHeaderFooter(_doc, address.SectionIndex, address.UseFinalSectionStore,
                            HeaderFooterDialogPlanner.CommandSlotIndexFor(address.Slot), address.ParaIdx, source), index < last));
            }
            return new(FontOwner.HeaderFooter, _doc, (paragraph, hfCaret.Offset), spans, selection is null,
                paragraph, hfCaret.Offset);
        }
        if (SelectedCellRange is { } rectangle)
        {
            if (rectangle.TableBlock < 0 || rectangle.TableBlock >= _doc.Blocks.Count
                || _doc.Blocks[rectangle.TableBlock] is not Table table) return null;
            var seen = new HashSet<TableCell>(); var spans = new List<FontSpan>();
            for (var row = Math.Max(0, rectangle.MinRow); row <= rectangle.MaxRow && row < table.Rows.Count; row++)
                for (var col = Math.Max(0, rectangle.MinCol); col <= rectangle.MaxCol; col++)
                {
                    var entry = CanonicalCellEntry(table, rectangle.TableBlock, row, col);
                    if (entry is not { } cell || !seen.Add(cell.Cell)) continue;
                    for (var paragraph = 0; paragraph < cell.Cell.Paragraphs.Count; paragraph++)
                        spans.Add(CellFontSpan(cell.TableBlock, cell.Row, cell.Col, paragraph, 0,
                            cell.Cell.Paragraphs[paragraph].PlainText.Length) with { IncludesMark = true });
                }
            return spans.Count == 0 ? null : new(FontOwner.Cell, _doc, (table, rectangle), spans, false);
        }
        if (_cellCaret is { } cellCaret)
        {
            if (GetCellModel(cellCaret.TableBlock, cellCaret.Row, cellCaret.Col) is not { } cell
                || cellCaret.ParaIdx < 0 || cellCaret.ParaIdx >= cell.Paragraphs.Count) return null;
            var start = cellCaret; var end = cellCaret;
            if (_cellAnchor is { } anchor)
            {
                if (anchor.TableBlock != cellCaret.TableBlock) return null;
                if (CompareCellEndpoints(anchor, cellCaret) <= 0) start = anchor; else end = anchor;
                if (anchor.Row != cellCaret.Row || anchor.Col != cellCaret.Col)
                    return ResolveCrossCellFontTarget(start, end);
            }
            if (start.ParaIdx < 0 || end.ParaIdx >= cell.Paragraphs.Count) return null;
            var spans = new List<FontSpan>();
            for (var index = start.ParaIdx; index <= end.ParaIdx; index++)
                spans.Add(CellFontSpan(cellCaret.TableBlock, cellCaret.Row, cellCaret.Col, index,
                    index == start.ParaIdx ? start.Offset : 0,
                    index == end.ParaIdx ? end.Offset : cell.Paragraphs[index].PlainText.Length) with { IncludesMark = index < end.ParaIdx });
            return new(FontOwner.Cell, _doc, (cell.Paragraphs[cellCaret.ParaIdx], cellCaret.Offset), spans,
                start.ParaIdx == end.ParaIdx && start.Offset == end.Offset, cell.Paragraphs[cellCaret.ParaIdx], cellCaret.Offset);
        }
        if (NormalizedSelection() is { } bodySelection)
        {
            var ranges = FontBodyTextRanges(bodySelection);
            if (ranges.Count == 0) return null;
            var spans = ranges.Select(range =>
            {
                var block = range.Start.BlockIndex;
                var source = (Paragraph)_doc.Blocks[block];
                return new FontSpan(source, range.Start.Offset, range.End.Offset,
                    () => block < _doc.Blocks.Count ? _doc.Blocks[block] as Paragraph : null,
                    edit => new ReplaceParagraphRunsCommand(block, edit), () => FontParagraphRangeIsEditable(source, range.Start.Offset, range.End.Offset),
                    ParagraphFormattingTarget.ForBody(_doc, block, source), block < bodySelection.End.Block);
            }).ToArray();
            return new(FontOwner.Body, _doc, bodySelection, spans, false, BodyRanges: ranges);
        }
        if (CurrentParagraph() is not { } body || !FontParagraphRangeIsEditable(body, _caret.Offset, _caret.Offset)) return null;
        return new(FontOwner.Body, _doc, (body, _caret.Offset), [], true, body, _caret.Offset);
    }

    private ShapeCharacterFormattingPreparation? CaptureHeaderFooterFontPreparation(
        out HeaderFooterShapeCaretState start, out HeaderFooterShapeCaretState end)
    {
        start = end = null!;
        if (IsEditingLocked || !HeaderFooterShapeRange(out start, out end)
            || start.ParagraphIndex != end.ParagraphIndex || start.Offset >= end.Offset
            || !HeaderFooterShapeCanWrite(start, end)) return null;
        var session = _editingSession;
        var preparation = session.CaptureHeaderFooterShapeCharacterFormatting(start.Target,
            start.ParagraphIndex, start.Source, start.Offset, end.Offset);
        return preparation is not null && ReferenceEquals(session, _editingSession)
            && session.IsHeaderFooterShapeCharacterFormattingCurrent(preparation) ? preparation : null;
    }

    private bool TryHeaderFooterFontInsertionPoint(out HeaderFooterShapeCaretState caret,
        out StoryParagraphRangePoint point)
    {
        point = default;
        if (!HeaderFooterShapeRange(out caret, out var end) || IsEditingLocked
            || !RestrictEditingPolicy.Allows(RestrictEditingOperationKind.BodyFormatting)
            || caret.ParagraphIndex != end.ParagraphIndex || caret.Offset != end.Offset
            || !HeaderFooterShapeCanWrite(caret, end)
            || !TryHeaderFooterShapePoint(caret.Source, caret.Offset, out point) || point.AfterAtomic)
            return false;
        var source = caret.Source;
        if (caret.Target.Shape.TextParagraphs.Count(paragraph => ReferenceEquals(paragraph, source)) != 1) return false;
        return point.SourceRun is not { } run || !StoryParagraphRunEditPlanner.IsAtomic(run)
            && caret.Source.Runs.Count(candidate => ReferenceEquals(candidate, run)) == 1
            && run.Revision is RevisionKind.None or RevisionKind.Inserted
            && run.MoveRevisionId is null && run.NestedRevision is null
            && run.Control?.Kind is null or ContentControlKind.PlainText or ContentControlKind.RichText;
    }

    private bool HeaderFooterFontInsertionIsCurrent(HeaderFooterFontInsertion insertion) =>
        ReferenceEquals(insertion.Session, _editingSession) && ReferenceEquals(insertion.Commands, _bus)
        && ReferenceEquals(insertion.Binding, _caretBindingIdentity) && insertion.Generation == _clipboardModelGeneration
        && insertion.Witness.IsCurrent && TryHeaderFooterFontInsertionPoint(out var caret, out var point)
        && ReferenceEquals(caret.Source, insertion.Caret.Source) && ReferenceEquals(caret.Target.Shape, insertion.Caret.Target.Shape)
        && caret.ParagraphIndex == insertion.Caret.ParagraphIndex && caret.Offset == insertion.Caret.Offset && point == insertion.Point;

    private FontTarget? ResolveHeaderFooterFontTarget()
    {
        if (TryHeaderFooterFontInsertionPoint(out var caret, out var point))
        {
            var insertionWitness = CaptureHeaderFooterShapeClipboardWitness();
            if (insertionWitness is null) return null;
            var owner = new HeaderFooterFontInsertion(caret, point, _editingSession, _bus, _caretBindingIdentity,
                _clipboardModelGeneration, insertionWitness);
            if (!HeaderFooterFontInsertionIsCurrent(owner)) return null;
            return new(FontOwner.HeaderFooterShape, _doc, (caret.Target.Shape, caret.Source, point), [], true,
                caret.Source, caret.Offset, HeaderFooterInsertion: owner);
        }
        var preparation = CaptureHeaderFooterFontPreparation(out var start, out var end);
        var session = _editingSession;
        if (preparation is null || CaptureHeaderFooterShapeClipboardWitness() is not { IsCurrent: true } witness
            || !ReferenceEquals(session, _editingSession)
            || !session.IsHeaderFooterShapeCharacterFormattingCurrent(preparation)) return null;
        return new(FontOwner.HeaderFooterShape, _doc, (start.Target.Shape, start.ParagraphIndex, start.Offset, end.Offset),
            [], false, start.Source, start.Offset, HeaderFooterShape: new(start, end, session, preparation, witness));
    }

    private IReadOnlyList<DocumentTextRange> FontBodyTextRanges((DocPosition Start, DocPosition End) selection)
    {
        var ranges = new List<DocumentTextRange>();
        for (var block = selection.Start.Block; block <= selection.End.Block && block < _doc.Blocks.Count; block++)
            if (DocumentTextRangeProjection.TryProject(_doc, block,
                block == selection.Start.Block ? selection.Start.Offset : 0,
                block == selection.End.Block ? selection.End.Offset : int.MaxValue, out var range)) ranges.Add(range);
        return ranges;
    }

    private bool FontParagraphRangeIsEditable(Paragraph paragraph, int from, int to)
    {
        if (IsEditingLocked || ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl)) return false;
        var offset = 0;
        foreach (var run in paragraph.Runs)
        {
            var end = offset + run.Text.Length;
            var touched = from == to ? from > offset && from < end : Math.Min(to, end) > Math.Max(from, offset);
            if (touched && run.Control is not null
                && !ContentControlInteractionPlanner.CanEditContentControlText(run, RestrictEditingPolicy)) return false;
            offset = end;
        }
        return true;
    }

    private bool CurrentFindNestedCueIsActive() => !HasNativeNoteCaret && _bodyNestedCaret is null && _findNested is { } nested && nested.Caret == CaptureFindMarkCaret();

    private IDocumentCommand HeaderFooterFontCommand(HfTarget address, Paragraph source, Action<Paragraph> edit)
    {
        // The model command accepts a flat ordinal, then captures its canonical source address on
        // first Apply. Resolve that ordinal now; never send an earlier visual/flat index after reorder.
        var resolved = ResolveOrderedHfTarget(address);
        HeaderFooter.ValidateOrderedDocumentOwnership(_doc);
        return new FreeW.Core.Model.EditHeaderFooterParagraphCommand(resolved.SectionIndex, resolved.UseFinalSectionStore,
            HeaderFooterDialogPlanner.CommandSlotIndexFor(resolved.Slot), resolved.ParaIdx, paragraph =>
            {
                if (!ReferenceEquals(paragraph, source))
                    throw new HeaderFooterIntegrityException("StaleAddress", "The font target no longer owns this paragraph.");
                edit(paragraph);
            });
    }

    private FontSpan CellFontSpan(int block, int row, int col, int paragraph, int from, int to)
    {
        var source = GetCellParagraph(block, row, col, paragraph)!;
        return new(source, from, to, () => GetCellParagraph(block, row, col, paragraph),
            edit => new ReplaceCellParagraphRunsCommand(block, row, col, paragraph, edit),
            () => FontParagraphRangeIsEditable(source, from, to) && CellFontOwnerIsEditable(block, row, col),
            ParagraphFormattingTarget.ForCell(_doc, block, row, col, paragraph, source));
    }

    private bool CellFontOwnerIsEditable(int block, int row, int col)
    {
        if (block < 0 || block >= _doc.Blocks.Count || _doc.Blocks[block] is not Table table
            || row < 0 || row >= table.Rows.Count || GetCellModel(block, row, col) is not { } cell) return false;
        return !ContentControlInteractionPlanner.IsBlockContentControlLocked(table.BlockContentControl)
            && !ContentControlInteractionPlanner.IsContentControlLocked(table.Rows[row].RowContentControl?.Properties)
            && !ContentControlInteractionPlanner.IsContentControlLocked(cell.CellContentControl?.Properties);
    }

    private bool FontTargetIsValid(FontTarget target)
    {
        if (!ReferenceEquals(target.Document, _doc) || IsEditingLocked) return false;
        if (target.HeaderFooterInsertion is { } insertion) return HeaderFooterFontInsertionIsCurrent(insertion);
        if (target.HeaderFooterShape is { } hf)
            return ReferenceEquals(hf.Session, _editingSession) && hf.Witness.IsCurrent
                && HeaderFooterShapeCanWrite(hf.Start, hf.End)
                && hf.Session.IsHeaderFooterShapeCharacterFormattingCurrent(hf.Preparation);
        if (target.Note is { } note) return NativeNoteFontRangeIsCurrent(note);
        if (target.Owner == FontOwner.HeaderFooter) HeaderFooter.ValidateOrderedDocumentOwnership(_doc);
        if (target.Collapsed && target.Owner == FontOwner.Body
            && (!ReferenceEquals(CurrentParagraph(), target.CaretParagraph) || !FontParagraphRangeIsEditable(target.CaretParagraph!, target.CaretOffset, target.CaretOffset))) return false;
        if (target.Shape is { } owner)
        {
            if (!TryGetShapeTextTarget(owner.Block, owner.Run, owner.Path, out var anchorRun, out var current)
                || !ReferenceEquals(current, owner.Shape)
                || owner.Block < 0 || owner.Block >= _doc.Blocks.Count
                || _doc.Blocks[owner.Block] is not Paragraph anchor
                || ContentControlInteractionPlanner.IsBlockContentControlLocked(anchor.BlockContentControl)
                || anchorRun.Control is not null
                    && !ContentControlInteractionPlanner.CanEditContentControlText(anchorRun, RestrictEditingPolicy)) return false;
            return Enumerable.Range(owner.StartParagraph, owner.EndParagraph - owner.StartParagraph + 1)
                .All(index => index >= 0 && index < current.TextParagraphs.Count
                    && FontParagraphRangeIsEditable(current.TextParagraphs[index],
                        index == owner.StartParagraph ? owner.Start : 0,
                        index == owner.EndParagraph ? owner.End : current.TextParagraphs[index].PlainText.Length)
                    && FontRangeHasWholeAtomicRuns(current.TextParagraphs[index],
                        index == owner.StartParagraph ? owner.Start : 0,
                        index == owner.EndParagraph ? owner.End : current.TextParagraphs[index].PlainText.Length));
        }
        return target.Spans.All(span => ReferenceEquals(span.Read(), span.Paragraph)
            && span.Start >= 0 && span.End >= span.Start && span.End <= span.Paragraph.PlainText.Length
            && span.Allowed() && FontRangeHasWholeAtomicRuns(span));
    }

    private static bool FontRangeHasWholeAtomicRuns(FontSpan span) =>
        FontRangeHasWholeAtomicRuns(span.Paragraph, span.Start, span.End);

    private static bool FontRangeHasWholeAtomicRuns(Paragraph paragraph, int from, int to)
    {
        var offset = 0;
        foreach (var run in paragraph.Runs)
        {
            var end = offset + run.Text.Length;
            if (StoryParagraphRunEditPlanner.IsAtomic(run) && Math.Min(to, end) > Math.Max(from, offset)
                && (from > offset || to < end)) return false;
            offset = end;
        }
        return true;
    }

    private FontTarget? ActiveFontTarget()
    {
        var target = _executingFontTarget ?? ResolveFontTarget();
        if (target is not null && FontTargetIsValid(target)) return target;
        if (_executingFontTarget is not null)
            throw new InvalidOperationException("The captured Font target changed during its formatting plan.");
        return null;
    }

    private static IEnumerable<RunFormatting> FontTargetFormats(FontTarget target)
    {
        if (target.HeaderFooterShape is { } hf)
        {
            foreach (var format in FontRangeFormats(hf.Start.Source, hf.Start.Offset, hf.End.Offset)) yield return format;
        }
        else if (target.Note is { } note)
        {
            foreach (var format in FontRangeFormats(note.Address.Paragraph, note.From, note.To)) yield return format;
        }
        else if (target.Shape is { } shape)
        {
            for (var index = shape.StartParagraph; index <= shape.EndParagraph; index++)
            {
                var paragraph = shape.Shape.TextParagraphs[index];
                foreach (var format in FontRangeFormats(paragraph,
                    index == shape.StartParagraph ? shape.Start : 0,
                    index == shape.EndParagraph ? shape.End : paragraph.PlainText.Length)) yield return format;
                if (index < shape.EndParagraph) yield return paragraph.MarkFormatting ?? RunFormatting.Default;
            }
        }
        else foreach (var span in target.Spans)
        {
            foreach (var format in FontRangeFormats(span.Paragraph, span.Start, span.End)) yield return format;
            if (span.IncludesMark) yield return ParagraphMarkFormatting.GetRawSeed(span.Paragraph);
        }
    }

    private static IEnumerable<RunFormatting> FontRangeFormats(Paragraph paragraph, int from, int to)
    {
        var offset = 0;
        foreach (var run in paragraph.Runs)
        {
            var end = offset + run.Text.Length;
            if (Math.Min(to, end) > Math.Max(from, offset)) yield return run.Formatting;
            offset = end;
        }
    }

    private RunFormatting FontCaretFormatting(FontTarget target) =>
        target.Collapsed && CurrentPendingNamedStyle() is { } named && ReferenceEquals(named.Paragraph, target.CaretParagraph)
            ? named.Formatting : _pendingFontFormatting is { } pending && SameFontInsertionTarget(pending.Target, target)
            ? pending.Formatting : target.Owner == FontOwner.Body && _pendingRunFmt is { } bodyPending
                ? bodyPending : target.CaretParagraph!.Runs.Count == 0
                    ? target.CaretParagraph.MarkFormatting ?? RunFormatting.Default
                    : ActiveFormatting(target.CaretParagraph, target.CaretOffset);

    private static bool SameFontInsertionTarget(FontTarget first, FontTarget second) => first.Collapsed && second.Collapsed
        && first.Owner == second.Owner && ReferenceEquals(first.Document, second.Document) && Equals(first.Key, second.Key);

    private void ApplyTargetRunFormatting(Func<RunFormatting, RunFormatting> transform,
        PendingCharacterStylePolicy stylePolicy = PendingCharacterStylePolicy.PreserveSourceStyle,
        CharacterStyleUpdate bodyStyleUpdate = default)
    {
        if (ActiveFontTarget() is not { } target) return;
        if (target.HeaderFooterInsertion is not null)
        {
            if (bodyStyleUpdate != CharacterStyleUpdate.Preserve) return;
            var raw = _pendingFontFormatting is { } pending && SameFontInsertionTarget(pending.Target, target)
                ? pending.Formatting : ActiveFormatting(target.CaretParagraph!, target.CaretOffset);
            _pendingFontFormatting = new(target, transform(raw), CaptureTextCaretState(), stylePolicy);
            return;
        }
        if (target.HeaderFooterShape is not null)
        {
            if (_headerFooterFontEdits is { } collected)
            {
                collected.Edits.Add((transform, _closedFontDialogStep));
                if (bodyStyleUpdate != CharacterStyleUpdate.Preserve) collected.StyleUpdate = bodyStyleUpdate;
            }
            else if (_executingFontTarget is null)
                TryExecuteHeaderFooterFontPlan(target, "Character Formatting",
                    () => ApplyTargetRunFormatting(transform, stylePolicy, bodyStyleUpdate));
            return; // A recognized HF domain cannot retry a dormant BODY selection.
        }
        if (target.Collapsed)
        {
            var formatting = transform(FontCaretFormatting(target));
            // A later manual overlay does not undo an explicit reset at this same live target.
            if (_pendingFontFormatting is { StylePolicy: PendingCharacterStylePolicy.SuppressInferredStyle } previous
                && SameFontInsertionTarget(previous.Target, target) && FontTargetIsValid(previous.Target))
                stylePolicy = PendingCharacterStylePolicy.SuppressInferredStyle;
            _pendingFontFormatting = new(target, formatting, CaptureTextCaretState(), stylePolicy);
            if (target.Owner == FontOwner.Body) _pendingRunFmt = formatting;
            UpdatePendingNamedStyleFormatting(formatting);
            return;
        }
        if (target.Note is { } note)
        {
            NoteEditorPlanner.FormatLiteral(note.Address, note.From, note.To, transform, bodyStyleUpdate,
                RevisionAuthor, _editingSession.RevisionDateXmlForEdit())?.Execute(_bus, "Character Formatting");
            return;
        }
        if (target.Owner == FontOwner.Body)
        {
            if (bodyStyleUpdate == CharacterStyleUpdate.Preserve)
                _editingSession.TryApplyRunFormatting(target.BodyRanges!, FontBodyMarkBlockIndices(target), transform);
            else
                _editingSession.TryApplyRunFormatting(target.BodyRanges!, FontBodyMarkBlockIndices(target), transform, bodyStyleUpdate);
            return;
        }
        if (bodyStyleUpdate != CharacterStyleUpdate.Preserve && target.Owner is FontOwner.Cell or FontOwner.HeaderFooter)
        {
            // This bounded range uses prepared values and exact source ownership, not a late rebuild.
            if (target.Spans.Count == 1 && target.Spans[0] is { IncludesMark: false, SourceOwner: { } source } span)
                RunTextGesture("Character Formatting", () =>
                    _editingSession.TryApplyOwnedLiteralCharacterFormatting(source, span.Start, span.End, transform, bodyStyleUpdate));
            return; // A recognized unsupported/stale story must never borrow the BODY selection.
        }
        if (bodyStyleUpdate != CharacterStyleUpdate.Preserve && target.Shape is { } selectedShape)
        {
            // Explicit style operations use one original literal paragraph, never the raw-only
            // paragraph-list replacement below. Unsupported shape selections consume this domain.
            if (selectedShape.StartParagraph != selectedShape.EndParagraph
                || selectedShape.Start >= selectedShape.End
                || _doc.Blocks.ElementAtOrDefault(selectedShape.Block) is not Paragraph anchor) return;
            var source = selectedShape.Shape.TextParagraphs[selectedShape.StartParagraph];
            ShapeTextSourceTarget owner;
            try
            {
                owner = ShapeTextSourceTarget.ForBody(_doc, selectedShape.Block, anchor, selectedShape.Run, selectedShape.Path);
            }
            catch (InvalidOperationException) { return; }
            RunTextGesture("Character Formatting", () =>
            {
                var document = _doc; var bus = _bus; var binding = _caretBindingIdentity;
                var generation = _clipboardModelGeneration; var state = CaptureTextCaretState();
                var executing = _executingFontTarget;
                var caret = _shapeCaret; var selectionAnchor = _shapeSelectionAnchor;
                var caretOffset = caret is { } active ? ShapeTextOffset(selectedShape.Shape, active) : 0;
                var anchorOffset = selectionAnchor is { } fixedEnd ? ShapeTextOffset(selectedShape.Shape, fixedEnd) : 0;
                var accepted = _editingSession.TryApplyShapeLiteralCharacterFormatting(owner,
                    selectedShape.StartParagraph, source, selectedShape.Start, selectedShape.End, transform,
                    bodyStyleUpdate, () => ReferenceEquals(_doc, document) && ReferenceEquals(_bus, bus)
                        && ReferenceEquals(_caretBindingIdentity, binding) && generation == _clipboardModelGeneration
                        && ReferenceEquals(_executingFontTarget, executing)
                        && SameClipboardCaret(state, CaptureTextCaretState()) && FontTargetIsValid(target));
                if (accepted && ReferenceEquals(_doc, document) && ReferenceEquals(_bus, bus)
                    && ReferenceEquals(_caretBindingIdentity, binding) && _shapeCaret == caret
                    && _shapeSelectionAnchor == selectionAnchor && SamePath(_activeShapeTextChildPath, state.ShapeChildPath))
                {
                    if (caret is { } current)
                        _shapeCaret = ShapeTextPositionAtOffset(selectedShape.Shape, current.BlockIndex, current.RunIndex,
                            current.TextParagraphIndex, caretOffset);
                    if (selectionAnchor is { } previous)
                        _shapeSelectionAnchor = ShapeTextPositionAtOffset(selectedShape.Shape, previous.BlockIndex, previous.RunIndex,
                            previous.TextParagraphIndex, anchorOffset);
                }
                return accepted;
            });
            return;
        }
        if (!FontTargetFormats(target).Any(format => transform(format) != format)) return;
        if (target.Shape is { } shape)
        {
            var paragraphs = shape.Shape.TextParagraphs.Select((paragraph, index) =>
                DocumentModelCloner.CloneParagraphTextRange(paragraph,
                    index == shape.StartParagraph ? shape.Start : 0,
                    index == shape.EndParagraph ? shape.End : paragraph.PlainText.Length,
                    RevisionClonePolicy.Preserve,
                    index >= shape.StartParagraph && index <= shape.EndParagraph ? transform : null,
                    preserveUnselectedText: true)).ToArray();
            for (var index = 0; index < paragraphs.Length; index++)
                if (shape.Shape.TextParagraphs[index].Runs.Count == 0) paragraphs[index].Runs.Clear();
            for (var index = shape.StartParagraph; index < shape.EndParagraph; index++)
                paragraphs[index].MarkFormatting = transform(shape.Shape.TextParagraphs[index].MarkFormatting ?? RunFormatting.Default);
            var oldCaret = _shapeCaret;
            var oldAnchor = _shapeSelectionAnchor;
            var caretOffset = oldCaret is { } caret ? ShapeTextOffset(shape.Shape, caret) : 0;
            var anchorOffset = oldAnchor is { } anchor ? ShapeTextOffset(shape.Shape, anchor) : 0;
            _bus.Execute(new ReplaceShapeTextParagraphsCommand(shape.Block, shape.Run, paragraphs, shape.Path.Length == 0 ? null : shape.Path));
            if (_shapeCaret == oldCaret && oldCaret is { } current && current.BlockIndex == shape.Block && current.RunIndex == shape.Run)
            {
                _shapeCaret = ShapeTextPositionAtOffset(shape.Shape, shape.Block, shape.Run, current.TextParagraphIndex, caretOffset);
                _shapeSelectionAnchor = oldAnchor is { } previous
                    ? ShapeTextPositionAtOffset(shape.Shape, shape.Block, shape.Run, previous.TextParagraphIndex, anchorOffset) : null;
            }
            return;
        }
        var commands = target.Spans.Where(span => FontRangeFormats(span.Paragraph, span.Start, span.End)
            .Any(format => transform(format) != format)).Select(span =>
            {
                var edit = new FontRangeEdit(span.Start, span.End, transform);
                var command = span.Command(edit.Apply);
                return command is SourceBoundParagraphRunEditCommand ? command
                    : new ParagraphOwnerGuardedFontCommand(target.Document, FontSourceOwner(span), command);
            }).ToArray();
        DocumentUndoGroupExecutor.Execute(_bus, commands.Concat(FontMarkCommands(target, transform)).ToArray(), "Character Formatting");
    }

    private bool TryExecuteHeaderFooterFontPlan(FontTarget target, string label, Action applyPlan)
    {
        if (_executingFontTarget is not null || target.HeaderFooterShape is not { } hf || !FontTargetIsValid(target)) return false;
        var document = _doc; var bus = _bus; var binding = _caretBindingIdentity;
        var generation = _clipboardModelGeneration; var state = CaptureTextCaretState();
        var pendingBody = _pendingRunFmt; var pendingOwned = _pendingFontFormatting;
        return RunTextGesture(label, () =>
        {
            var collected = new HeaderFooterFontEdits();
            _executingFontTarget = target; _headerFooterFontEdits = collected;
            try
            {
                applyPlan();
                // Freeze the ephemeral edit list before providers or user transforms may reenter.
                var edits = collected.Edits.ToArray(); _headerFooterFontEdits = null;
                if (collected.Refused) return false;
                if (edits.Length == 0) return true;
                RunFormatting Composed(RunFormatting raw)
                {
                    foreach (var edit in edits) raw = edit.Apply(raw);
                    return raw;
                }
                return hf.Session.TryApplyHeaderFooterShapeCharacterFormatting(hf.Preparation, Composed,
                    collected.StyleUpdate, () => ReferenceEquals(_doc, document) && ReferenceEquals(_bus, bus)
                        && ReferenceEquals(_caretBindingIdentity, binding) && generation == _clipboardModelGeneration
                        && ReferenceEquals(_executingFontTarget, target)
                        && pendingBody == _pendingRunFmt && ReferenceEquals(pendingOwned, _pendingFontFormatting)
                        && SameClipboardCaret(state, CaptureTextCaretState()) && FontTargetIsValid(target));
            }
            finally { _headerFooterFontEdits = null; _executingFontTarget = null; }
        });
    }

    private IEnumerable<IDocumentCommand> FontMarkCommands(FontTarget target, Func<RunFormatting, RunFormatting> transform)
    {
        foreach (var span in target.Spans.Where(span => span.IncludesMark))
        {
            var seed = ParagraphMarkFormatting.GetRawSeed(span.Paragraph);
            var after = transform(seed);
            if (after != seed)
            {
                var resolver = new FontParagraphResolver(target.Document, FontSourceOwner(span));
                yield return new SetParagraphMarkFormattingCommand(target.Document, span.Paragraph, resolver.Resolve, after);
            }
        }
    }

    private static IReadOnlyList<int> FontBodyMarkBlockIndices(FontTarget target) =>
        target.Spans.Select((span, index) => (span, index))
            .Where(item => item.span.IncludesMark)
            .Select(item => target.BodyRanges![item.index].Start.BlockIndex).ToArray();

    private void ToggleTargetRunFlag(Func<RunFormatting, bool> get, Func<RunFormatting, bool, RunFormatting> set)
    {
        if (ActiveFontTarget() is not { } target) return;
        if (target.HeaderFooterInsertion is { } insertion)
        {
            var prototype = StoryParagraphRunEditPlanner.TypingRun(insertion.Caret.Source, insertion.Caret.Offset, string.Empty);
            if (_pendingFontFormatting is { } pending && SameFontInsertionTarget(pending.Target, target)) prototype.Formatting = pending.Formatting;
            var desired = !get(DocumentRunFormattingResolver.Resolve(_doc, insertion.Caret.Source, prototype));
            var on = set(RunFormatting.Default, true); var off = set(RunFormatting.Default, false);
            var mask = (on.Bold != off.Bold ? RunToggleOverrides.Bold : 0)
                | (on.Italic != off.Italic ? RunToggleOverrides.Italic : 0)
                | (on.Underline != off.Underline ? RunToggleOverrides.Underline : 0)
                | (on.Strikethrough != off.Strikethrough ? RunToggleOverrides.Strikethrough : 0)
                | (on.AllCaps != off.AllCaps ? RunToggleOverrides.AllCaps : 0)
                | (on.SmallCaps != off.SmallCaps ? RunToggleOverrides.SmallCaps : 0)
                | (on.Hidden != off.Hidden ? RunToggleOverrides.Hidden : 0)
                | (on.DoubleStrikethrough != off.DoubleStrikethrough ? RunToggleOverrides.DoubleStrikethrough : 0);
            ApplyTargetRunFormatting(raw =>
            {
                var edited = set(raw, desired);
                return edited with
                {
                    ExplicitlyOff = desired ? edited.ExplicitlyOff & ~mask : edited.ExplicitlyOff | mask,
                    VerticalAlignExplicitBaseline = on.VerticalAlign != off.VerticalAlign
                        ? edited.VerticalAlign == VerticalAlign.Baseline : edited.VerticalAlignExplicitBaseline,
                };
            });
            return;
        }
        if (target.HeaderFooterShape is { } hf)
        {
            var hfFormats = RunsInHeaderFooterShapeRange(hf.Start.Source, hf.Start.Offset, hf.End.Offset).Select(run =>
            {
                var detached = RevisionEditPlanner.CloneRunWithText(run, run.Text);
                if (_headerFooterFontEdits is { } collected)
                {
                    if (!collected.TryQuery(run.Formatting, out var query)) { collected.Refused = true; return null; }
                    detached.Formatting = query;
                }
                return DocumentRunFormattingResolver.Resolve(_doc, hf.Start.Source, detached);
            }).ToArray();
            if (hfFormats.Length == 0 || hfFormats.Any(format => format is null)) return;
            var hfValue = !hfFormats.All(format => get(format!));
            // Identify the Boolean field through the same native setter, preserving explicit-off
            // semantics for inherited character styles without flattening any resolved formatting.
            var on = set(RunFormatting.Default, true); var off = set(RunFormatting.Default, false);
            var mask = (on.Bold != off.Bold ? RunToggleOverrides.Bold : 0)
                | (on.Italic != off.Italic ? RunToggleOverrides.Italic : 0)
                | (on.Underline != off.Underline ? RunToggleOverrides.Underline : 0)
                | (on.Strikethrough != off.Strikethrough ? RunToggleOverrides.Strikethrough : 0)
                | (on.AllCaps != off.AllCaps ? RunToggleOverrides.AllCaps : 0)
                | (on.SmallCaps != off.SmallCaps ? RunToggleOverrides.SmallCaps : 0)
                | (on.Hidden != off.Hidden ? RunToggleOverrides.Hidden : 0)
                | (on.DoubleStrikethrough != off.DoubleStrikethrough ? RunToggleOverrides.DoubleStrikethrough : 0);
            ApplyTargetRunFormatting(raw =>
            {
                var edited = set(raw, hfValue);
                return edited with
                {
                    ExplicitlyOff = hfValue ? edited.ExplicitlyOff & ~mask : edited.ExplicitlyOff | mask,
                    VerticalAlignExplicitBaseline = on.VerticalAlign != off.VerticalAlign
                        ? edited.VerticalAlign == VerticalAlign.Baseline : edited.VerticalAlignExplicitBaseline,
                };
            });
            return;
        }
        if (target.Owner == FontOwner.Body && !target.Collapsed)
        {
            // Native closed toggles use the effective selection, while the shared raw-toggle API
            // remains available to its existing callers. Only these representable fields opt in.
            var on = set(RunFormatting.Default, true); var off = set(RunFormatting.Default, false);
            var mask = (on.Bold != off.Bold ? RunToggleOverrides.Bold : 0)
                | (on.Italic != off.Italic ? RunToggleOverrides.Italic : 0)
                | (on.Underline != off.Underline ? RunToggleOverrides.Underline : 0)
                | (on.Strikethrough != off.Strikethrough ? RunToggleOverrides.Strikethrough : 0)
                | (on.AllCaps != off.AllCaps ? RunToggleOverrides.AllCaps : 0)
                | (on.SmallCaps != off.SmallCaps ? RunToggleOverrides.SmallCaps : 0)
                | (on.Hidden != off.Hidden ? RunToggleOverrides.Hidden : 0)
                | (on.DoubleStrikethrough != off.DoubleStrikethrough ? RunToggleOverrides.DoubleStrikethrough : 0);
            var vertical = on.VerticalAlign != off.VerticalAlign
                && on.VerticalAlign is VerticalAlign.Superscript or VerticalAlign.Subscript
                && off.VerticalAlign == VerticalAlign.Baseline;
            if (mask == RunToggleOverrides.None && !vertical)
            {
                _editingSession.TryToggleRunFormatting(target.BodyRanges!, FontBodyMarkBlockIndices(target), get, set);
                return;
            }
            var effective = new List<RunFormatting>();
            foreach (var span in target.Spans)
            {
                var offset = 0;
                foreach (var run in span.Paragraph.Runs)
                {
                    var end = offset + run.Text.Length;
                    if (Math.Min(span.End, end) > Math.Max(span.Start, offset))
                        effective.Add(DocumentRunFormattingResolver.Resolve(_doc, span.Paragraph, run));
                    offset = end;
                }
                if (span.IncludesMark)
                    effective.Add(DocumentRunFormattingResolver.Resolve(_doc, span.Paragraph,
                        ParagraphMarkFormatting.GetRawSeed(span.Paragraph)));
            }
            if (effective.Count == 0) return;
            var desired = !effective.All(get);
            ApplyTargetRunFormatting(raw =>
            {
                var edited = set(raw, desired);
                return edited with
                {
                    ExplicitlyOff = desired ? edited.ExplicitlyOff & ~mask : edited.ExplicitlyOff | mask,
                    VerticalAlignExplicitBaseline = vertical
                        ? edited.VerticalAlign == VerticalAlign.Baseline : edited.VerticalAlignExplicitBaseline,
                };
            });
            return;
        }
        var formats = target.Collapsed ? new[] { FontCaretFormatting(target) } : FontTargetFormats(target).ToArray();
        if (formats.Length == 0) return;
        var allSet = formats.All(get);
        // Retain the established collapsed-body toggle policy for existing ribbon callers.
        if (target.Collapsed && target.Owner == FontOwner.Body)
            allSet &= ParaCells(target.CaretParagraph!).All(cell => get(cell.Fmt));
        var value = !allSet;
        ApplyTargetRunFormatting(formatting => set(formatting, value));
    }

    private PendingFontFormatting? PendingHeaderFooterShapeFontInsertion()
    {
        if (_pendingFontFormatting is not { Target.HeaderFooterInsertion: { } insertion } pending) return null;
        if (HeaderFooterFontInsertionIsCurrent(insertion)) return pending;
        _pendingFontFormatting = null;
        return null;
    }

    private RunFormatting? PendingFontFormattingForCurrentCaret(Paragraph paragraph, int offset)
    {
        if (CurrentPendingNamedStyle() is { } named && ReferenceEquals(named.Paragraph, paragraph)) return named.Formatting;
        if (_pendingFontFormatting is { } pending)
        {
            var target = ResolveFontTarget();
            if (target is not null && FontTargetIsValid(target) && SameFontInsertionTarget(pending.Target, target)
                && ReferenceEquals(target.CaretParagraph, paragraph) && target.CaretOffset == offset) return pending.Formatting;
            return null;
        }
        return _shapeCaret is null && _hfCaret is null && _cellCaret is null ? _pendingRunFmt : null;
    }

    private bool CanComposePendingBodyCharacterStyle(Paragraph paragraph, int offset, RunFormatting? formatting)
    {
        if (_pendingNamedStyle is not null
            || _pendingFontFormatting is not { StylePolicy: PendingCharacterStylePolicy.PreserveSourceStyle } pending
            || pending.Target.Owner != FontOwner.Body || !ReferenceEquals(formatting, pending.Formatting)
            || !ReferenceEquals(_pendingRunFmt, pending.Formatting)
            || !ReferenceEquals(pending.Target.CaretParagraph, paragraph) || pending.Target.CaretOffset != offset)
            return false;
        var current = ResolveFontTarget();
        return current is { Owner: FontOwner.Body, Collapsed: true }
            && SameFontInsertionTarget(pending.Target, current) && FontTargetIsValid(pending.Target);
    }


    private FontTarget? ResolveCrossCellFontTarget(
        (int TableBlock, int Row, int Col, int ParaIdx, int Offset) start,
        (int TableBlock, int Row, int Col, int ParaIdx, int Offset) end)
    {
        if (_doc.Blocks[start.TableBlock] is not Table table) return null;
        var spans = new List<FontSpan>();
        foreach (var cell in EnumerateLogicalCells(table, start.TableBlock))
        {
            var before = cell.Row < start.Row || cell.Row == start.Row && cell.Col < start.Col;
            var after = cell.Row > end.Row || cell.Row == end.Row && cell.Col > end.Col;
            if (before || after) continue;
            var first = cell.Row == start.Row && cell.Col == start.Col ? start.ParaIdx : 0;
            var last = cell.Row == end.Row && cell.Col == end.Col ? end.ParaIdx : cell.Cell.Paragraphs.Count - 1;
            if (first < 0 || last >= cell.Cell.Paragraphs.Count) return null;
            for (var paragraph = first; paragraph <= last; paragraph++)
                spans.Add(CellFontSpan(start.TableBlock, cell.Row, cell.Col, paragraph,
                    cell.Row == start.Row && cell.Col == start.Col && paragraph == first ? start.Offset : 0,
                    cell.Row == end.Row && cell.Col == end.Col && paragraph == last ? end.Offset : cell.Cell.Paragraphs[paragraph].PlainText.Length)
                    with { IncludesMark = !(cell.Row == end.Row && cell.Col == end.Col && paragraph == last) });
        }
        return spans.Count == 0 ? null : new(FontOwner.Cell, _doc, (table, start, end), spans, false);
    }

    private void DiscardFontPendingAfterCaretMove()
    {
        RetireStalePendingNamedStyle();
        if (_pendingFontFormatting is { } pending && !SameClipboardCaret(pending.Caret, CaptureTextCaretState()))
            ClearPendingFontFormatting();
    }

    private bool? InsertPendingHeaderFooterFontText(string text)
    {
        if (_hfCaret is not { } caret || GetHfParagraph(caret.Target) is not { } paragraph
            || PendingFontFormattingForCurrentCaret(paragraph, caret.Offset) is not { } formatting) return null;
        if (!HfTypingIsAllowed(caret.Target, caret.Offset)) return false;
        var insertion = StoryParagraphRunEditPlanner.TypingRun(paragraph, caret.Offset, text);
        insertion.Formatting = formatting;
        var previous = insertion.Control;
        if (previous?.WordMetadata is { ShowingPlaceholder: true } metadata)
            insertion.Control = previous with { WordMetadata = metadata with { ShowingPlaceholder = false } };
        var plan = StoryParagraphRunEditPlanner.PlanReplace(paragraph, caret.Offset, caret.Offset, [insertion],
            StoryParagraphAtomicEditPolicy.RejectPartial, previous, insertion.Control);
        if (plan is null || !HfEditIsAllowed(caret.Target, plan.StartOffset, plan.EndOffset)) return false;
        var inserted = HfApplyRunEdit(caret.Target, plan);
        if (inserted) ClearPendingFontFormatting();
        return inserted;
    }

    private bool TryInsertShapeFontText(
        (int BlockIndex, int RunIndex, int TextParagraphIndex, int TextRunIndex, int Offset) caret, string text)
    {
        if (!TryGetShapeTextTarget(caret.BlockIndex, caret.RunIndex, _activeShapeTextChildPath, out _, out var shape)
            || caret.TextParagraphIndex < 0 || caret.TextParagraphIndex >= shape.TextParagraphs.Count) return false;
        var paragraph = shape.TextParagraphs[caret.TextParagraphIndex];
        var offset = ShapeTextOffset(shape, caret);
        var formatting = PendingFontFormattingForCurrentCaret(paragraph, offset);
        if (formatting is null && !ParagraphMarkFormatting.IsOrdinaryEmpty(paragraph)) return false;
        if (!IsValidShapeTextPosition(shape, caret)
            || paragraph.Runs.ElementAtOrDefault(caret.TextRunIndex) is { } currentRun && !IsShapeTextRunEditable(currentRun)) return true;
        // A recognized empty/pending shape owner must refuse, never use a stale body or scalar route.
        if (!ShapeTextParagraphAllowsEditing(caret.BlockIndex, caret.RunIndex, paragraph, _activeShapeTextChildPath)) return true;
        var insertion = StoryParagraphRunEditPlanner.TypingRun(paragraph, offset, text);
        if (formatting is not null) insertion.Formatting = formatting;
        var plan = StoryParagraphRunEditPlanner.PlanReplace(paragraph, offset, offset, [insertion],
            StoryParagraphAtomicEditPolicy.RejectPartial);
        if (plan is null) return true; // Recognized pending owner refuses; never fall back to another format.
        var paragraphs = shape.TextParagraphs.Select(source => DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve)).ToArray();
        plan.ApplyTo(paragraphs[caret.TextParagraphIndex]);
        _bus.Execute(new ReplaceShapeTextParagraphsCommand(caret.BlockIndex, caret.RunIndex, paragraphs, _activeShapeTextChildPath));
        _shapeCaret = ShapeTextPositionAtOffset(shape, caret.BlockIndex, caret.RunIndex, caret.TextParagraphIndex, plan.CaretOffset);
        _shapeSelectionAnchor = _shapeCaret;
        ClearPendingFontFormatting();
        InvalidateLayoutAndVisual();
        return true;
    }

    private void ClearPendingFontFormatting()
    { _pendingFontFormatting = null; _pendingRunFmt = null; _pendingNamedStyle = null; }
}
