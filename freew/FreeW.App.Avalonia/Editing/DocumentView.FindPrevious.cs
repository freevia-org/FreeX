using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;
using FreeW.App.Presentation.Ribbon;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    public bool FindPrevious(string query) => FindPrevious(query, new FindReplaceSearchOptions());
    public bool FindPrevious(string query, FindReplaceSearchOptions options) => FindPrevious(new FindReplaceSearchRequest(query, options));

    private sealed record FindNavigationWitness(FindMarkCaretState Caret,
        IReadOnlyList<(ParagraphFormattingTarget Owner, string Raw)> Sources, int BeforeMarkRun = int.MaxValue);
    private FindNavigationWitness? _findNavigationWitness;

    private void CaptureFindNavigationWitness(FindReplaceMatch match)
    {
        var sources = new List<(ParagraphFormattingTarget, string)>();
        if (match.IsInHeaderFooter)
        {
            var story = match.HeaderFooterIsFooter!.Value ? _doc.Footer : _doc.Header;
            var index = match.HeaderFooterParagraphIndex!.Value;
            if (story is not null && index >= 0 && index < story.Paragraphs.Count)
            {
                var source = story.Paragraphs[index];
                sources.Add((ParagraphFormattingTarget.ForHeaderFooter(_doc, _doc.Sections.Count - 1, true,
                    match.HeaderFooterIsFooter.Value ? 1 : 0, index, source), source.PlainText));
            }
        }
        else if (match.IsInTableCell && GetCellModel(match.Block, match.TableRow!.Value, match.TableCol!.Value) is { } cell)
        {
            for (var index = match.TableParagraphIndex!.Value; index <= (match.EndParagraphIndex ?? match.TableParagraphIndex.Value); index++)
                sources.Add((ParagraphFormattingTarget.ForCell(_doc, match.Block, match.TableRow.Value, match.TableCol.Value, index, cell.Paragraphs[index]), cell.Paragraphs[index].PlainText));
        }
        else if (match.Block >= 0)
        {
            for (var index = match.Block; index <= (match.EndBlock ?? match.Block); index++)
                if (_doc.Blocks[index] is Paragraph source) sources.Add((ParagraphFormattingTarget.ForBody(_doc, index, source), source.PlainText));
        }
        _findNavigationWitness = new(CaptureFindMarkCaret(), sources.AsReadOnly());
    }

    private void SetFindNavigationBeginningMark(int mark)
    {
        if (_findNavigationWitness is { } current) _findNavigationWitness = current with { BeforeMarkRun = mark };
    }

    private sealed record NoteFindCueWitness(FindNestedState State, IReadOnlyList<(NativeNoteParagraph Target, string Raw)> Paragraphs);
    private NoteFindCueWitness? _noteFindCueWitness;

    private void CaptureNoteFindCueWitness(FindNestedState state)
    {
        _noteFindCueWitness = null;
        if (!HasLiveNoteBinding || !IsLiveNoteBindingCurrent) return;
        var paragraphs = NativeNoteParagraphs();
        var first = paragraphs.FindIndex(item => ReferenceEquals(item.Address.Paragraph, state.Match.SourceFirstParagraph));
        var last = paragraphs.FindIndex(item => ReferenceEquals(item.Address.Paragraph, state.Match.SourceLastParagraph));
        if (first < 0 || last < first) return;
        var owners = paragraphs.Skip(first).Take(last - first + 1).ToArray();
        if (owners.Any(item => !NativeNoteTargetIsCurrent(item))) return;
        _noteFindCueWitness = new(state, owners.Select(item => (item, item.Address.Paragraph.PlainText)).ToArray());
    }

    internal bool FindPrevious(FindReplaceSearchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (HasLiveNoteBinding && !IsLiveNoteBindingCurrent) return false;
        if (_findNavigationWitness is { } observed)
        {
            if (observed.Caret != CaptureFindMarkCaret()) _findNavigationWitness = null;
            else if (observed.Sources.Any(source => !source.Owner.IsCurrent || source.Owner.Paragraph.PlainText != source.Raw)) return false;
        }
        var visited = CurrentFindMarkMatch()?.MarkRunIndex ?? _findNavigationWitness?.BeforeMarkRun ?? int.MaxValue;
        var block = _caret.Block; var offset = _caret.Offset; Paragraph? source = null;
        FindReplaceNestedPosition? resume = null;
        (bool IsFooter, int ParagraphIndex, int Offset)? header = null;
        if (_hfCaret is { } hf)
        {
            if (!hf.Target.UseFinalSectionStore || hf.Target.Slot is not (HeaderFooterSlotKind.Header or HeaderFooterSlotKind.Footer)) return false;
            // Ordered story addresses retain the original paragraph owner while resolving its current ordinal.
            ResolveOrderedHfSelectionOwners(); hf = _hfCaret!.Value;
            var start = NormalizedHfSelection()?.Start;
            header = (hf.Target.Slot == HeaderFooterSlotKind.Footer, start?.ParagraphIndex ?? hf.Target.ParaIdx, start?.Offset ?? hf.Offset);
        }
        else if (_bodyNestedCaret is { } body)
        {
            if (!BodyNestedCurrent(body.Target) || _bodySelectionWitness is { } witness && !BodySelectionWitnessCurrent(witness)) return false;
            var first = TryGetBodySelection(out var selection) ? selection.Paragraphs[0].Target : body.Target;
            var display = selection is not null ? selection.Start : body.Offset;
            if (!TryMapCellFindBoundary(BodyNestedKeyboardParagraph(first), display, false, out offset)) return false;
            block = first.Block; source = first.Source;
            if (_findNested is { } current && current.Caret == CaptureFindMarkCaret() && ReferenceEquals(current.Match.SourceFirstParagraph, source))
            {
                if (current.Match.FirstMarkRunIndex >= 0) visited = current.Match.FirstMarkRunIndex;
                if (Equals(current.Request, request)) resume = current.Match.Beginning;
            }
        }
        else if (_nativeNoteCaret is { } note)
        {
            if (!NativeNoteTargetIsCurrent(note.Target)
                || _nativeNoteAnchor is { } anchor && !NativeNoteTargetIsCurrent(anchor.Target)) return false;
            var display = _nativeNoteAnchor is { } a && ReferenceEquals(a.Target.Address.Paragraph, note.Target.Address.Paragraph)
                ? Math.Min(a.Offset, note.Offset) : note.Offset;
            if (!TryMapCellFindBoundary(NoteKeyboardParagraph(note.Target), display, false, out offset)) return false;
            block = note.Target.Block; source = note.Target.Address.Paragraph;
            if (_findNested is { } current && current.Caret == CaptureFindMarkCaret() && ReferenceEquals(current.Match.SourceFirstParagraph, source))
            {
                if (current.Match.FirstMarkRunIndex >= 0) visited = current.Match.FirstMarkRunIndex;
                if (Equals(current.Request, request)) resume = current.Match.Beginning;
            }
        }
        else if (_findNested is { } cue && cue.Caret == CaptureFindMarkCaret())
        {
            if (HasLiveNoteBinding)
            {
                if (_noteFindCueWitness is not { } noteCue || !ReferenceEquals(noteCue.State, cue)
                    || noteCue.Paragraphs.Any(item => !NativeNoteTargetIsCurrent(item.Target) || item.Target.Address.Paragraph.PlainText != item.Raw)) return false;
                source = noteCue.Paragraphs[0].Target.Address.Paragraph;
            }
            else
            {
                if (_bodyFindCueEndpoint is not { } endpoint || !BodyFindCueCurrent(endpoint)) return false;
                source = endpoint.First.Source;
            }
            block = cue.Match.Block; offset = cue.Match.Start;
            if (cue.Match.FirstMarkRunIndex >= 0) visited = cue.Match.FirstMarkRunIndex;
            if (Equals(cue.Request, request)) resume = cue.Match.Beginning;
        }
        else if (_cellCaret is { } cell)
        {
            var selected = CurrentSelectionAsFindMatch();
            var paragraphIndex = selected?.TableParagraphIndex ?? cell.ParaIdx;
            source = GetCellParagraph(cell.TableBlock, cell.Row, cell.Col, paragraphIndex);
            block = cell.TableBlock;
            if (source is null) return false;
            if (selected is { } match) offset = match.Start;
            else if (!TryMapCellFindBoundary(block, cell.Row, cell.Col, paragraphIndex, cell.Offset, false, out offset)) return false;
        }
        else
        {
            var position = NormalizedSelection()?.Start ?? _caret;
            block = position.Block; offset = position.Offset;
            if (block < 0 || block >= _doc.Blocks.Count || _doc.Blocks[block] is not Paragraph paragraph) return false;
            source = paragraph;
            if (!TryMapBodyFindBoundary(block, offset, sourceToDisplay: false, out offset)) return false;
        }

        FindReplaceMatch? Header((bool IsFooter, int ParagraphIndex, int Offset)? before = null) =>
            FindReplaceDialogPlanner.FindPreviousMatch(_doc, request, 0, 0, null, before,
                before is null ? int.MaxValue : visited, FindReplaceWalkStage.HeaderFooter);
        FindReplaceBodyPlanner.OrderedMatch? bodyHit;
        FindReplaceMatch? headerHit = null;
        if (header is not null)
        {
            headerHit = Header(header);
            bodyHit = headerHit is null ? FindReplaceBodyPlanner.FindPreviousOrdered(_doc, request) : null;
            if (bodyHit is null && headerHit is null) headerHit = Header();
        }
        else
        {
            bodyHit = FindReplaceBodyPlanner.FindPreviousOrdered(_doc, request, block, source, offset, visited, resumeNested: resume);
            if (bodyHit is null && !HasLiveNoteBinding) headerHit = Header();
            if (bodyHit is null && headerHit is null)
                bodyHit = FindReplaceBodyPlanner.FindPreviousOrdered(_doc, request, block, source, offset, visited, wrapped: true, resumeNested: resume);
        }
        if (bodyHit?.Nested is { } nested)
        {
            if (TrySelectPreviousBodyRange(request, nested) || TrySelectNativeNoteFind(request, nested)) return true;
            if (_laidOutWidth < 0) Relayout(FallbackWidth);
            var first = _bodyNestedRegions.Select(region => region.Target).FirstOrDefault(target => ReferenceEquals(target.Source, nested.SourceFirstParagraph));
            var last = _bodyNestedRegions.Select(region => region.Target).FirstOrDefault(target => ReferenceEquals(target.Source, nested.SourceLastParagraph));
            ClearBodyNestedCaret(); ShowFindNestedMatch(request, nested, nested.End);
            if (!HasLiveNoteBinding && first is not null && last is not null)
                _bodyFindCueEndpoint = CaptureBodyFindCueEndpoint(_findNested!, first, last);
            return true;
        }
        if ((bodyHit?.Ordinary ?? headerHit) is not { } found) return false;
        _bodyFindCueEndpoint = null; _findNested = null; FindNestedMatch = null; _noteFindCueWitness = null;
        if (!SelectFindReplaceMatch(found)) return false;
        if (bodyHit is not null) SetFindNavigationBeginningMark(bodyHit.BeginningMarkRunIndex);
        Focus(); InvalidateVisual(); ScrollToCaretRequested?.Invoke(); return true;
    }

    // The native body caret uses displayed glyph offsets, just like a cell caret. A field's
    // cached source text can have a different length from its displayed result; only exact
    // boundaries may cross between those coordinate spaces.
    private bool TryMapBodyFindBoundary(int block, int offset, bool sourceToDisplay, out int mapped)
    {
        mapped = 0;
        return block >= 0 && block < _doc.Blocks.Count && _doc.Blocks[block] is Paragraph paragraph
            && TryMapCellFindBoundary(new(paragraph, block), offset, sourceToDisplay, out mapped);
    }

    private bool TrySelectPreviousBodyRange(FindReplaceSearchRequest request, FindReplaceNestedMatch match)
    {
        if (HasLiveNoteBinding) return false;
        if (_laidOutWidth < 0) Relayout(FallbackWidth);
        var first = _bodyNestedRegions.Select(region => region.Target).FirstOrDefault(target => ReferenceEquals(target.Source, match.SourceFirstParagraph));
        var last = _bodyNestedRegions.Select(region => region.Target).FirstOrDefault(target => ReferenceEquals(target.Source, match.SourceLastParagraph));
        if (first is null || last is null || !BodyNestedCurrent(first) || !BodyNestedCurrent(last) || !SameBodyCell(first, last)
            || !BodyTableCellOrder.TryMapParagraphSpliceHints(first.Cell, first.ParagraphIndex, last.ParagraphIndex - first.ParagraphIndex + 1,
                last.ParagraphIndex - first.ParagraphIndex + 1, out _)
            || !TryMapCellFindBoundary(BodyNestedKeyboardParagraph(first), match.Start, true, out var from)
            || !TryMapCellFindBoundary(BodyNestedKeyboardParagraph(last), match.EndOffset, true, out var to)) return false;
        PlaceBodyNestedCaret(first, from); PlaceBodyNestedCaret(last, to, extend: true);
        _findNested = new(request, match, match.End, CaptureFindMarkCaret()); _bodyFindCueEndpoint = null;
        Focus(); ScrollToCaretRequested?.Invoke(); return true;
    }
}
