using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record BodyFindCueParagraph(BodyNestedParagraph Target, string RawText);
    private sealed record BodyFindCueEndpoint(FindNestedState State, BodyNestedParagraph First,
        BodyNestedParagraph Last, IReadOnlyList<BodyFindCueParagraph> Paragraphs);
    private BodyFindCueEndpoint? _bodyFindCueEndpoint;

    private BodyFindCueEndpoint? CaptureBodyFindCueEndpoint(FindNestedState state,
        BodyNestedParagraph first, BodyNestedParagraph last)
    {
        if (!BodyNestedCurrent(first) || !BodyNestedCurrent(last) || !ReferenceEquals(first.Cell, last.Cell)
            || last.ParagraphIndex < first.ParagraphIndex) return null;
        var observed = new List<BodyFindCueParagraph>();
        for (var index = first.ParagraphIndex; index <= last.ParagraphIndex; index++)
        {
            var target = CaptureBodyNestedParagraph(first.Block, first.Table, first.Cell,
                first.Row, first.Column, index, first.Ancestors);
            if (!BodyNestedCurrent(target)) return null;
            observed.Add(new(target, target.Source.PlainText));
        }
        if (!ReferenceEquals(observed[0].Target.Source, first.Source)
            || !ReferenceEquals(observed[^1].Target.Source, last.Source)) return null;
        return new(state, first, last, observed.AsReadOnly());
    }

    private bool BodyFindCueCurrent(BodyFindCueEndpoint endpoint) => ReferenceEquals(endpoint.State, _findNested)
        && endpoint.Paragraphs.Count == endpoint.Last.ParagraphIndex - endpoint.First.ParagraphIndex + 1
        && BodyNestedCurrent(endpoint.First) && BodyNestedCurrent(endpoint.Last)
        && endpoint.Paragraphs.All(witness => BodyNestedCurrent(witness.Target)
            && witness.Target.Source.PlainText == witness.RawText);

    private bool FindNextOrderedBody(FindReplaceSearchRequest request, int bodyOffset, int visitedMark)
    {
        FindReplaceMatch? Header((bool IsFooter, int ParagraphIndex, int Offset)? resume = null) =>
            FindReplaceDialogPlanner.FindNextMatch(_doc, request, 0, 0, null, resume,
                resume is null ? -1 : visitedMark, FindReplaceWalkStage.HeaderFooter);
        var headerPosition = CurrentFindReplaceHeaderFooterPosition();
        FindReplaceMatch? header = null;
        FindReplaceBodyPlanner.OrderedMatch? body = null;
        if (headerPosition is not null)
        {
            header = Header(headerPosition);
            if (header is null) body = FindReplaceBodyPlanner.FindNextOrdered(_doc, request);
            if (header is null && body is null) header = Header();
        }
        else
        {
            Paragraph? source = null;
            FindReplaceNestedPosition? resume = null;
            if (_bodyNestedCaret is { } nested)
            {
                if (!BodyNestedCurrent(nested.Target)
                    || _bodySelectionWitness is { } selected && !BodySelectionWitnessCurrent(selected)
                    || !TryMapCellFindBoundary(BodyNestedKeyboardParagraph(nested.Target), nested.Offset, false, out bodyOffset)) return false;
                source = nested.Target.Source;
            }
            else if (_findNested is { } cue && cue.Caret == CaptureFindMarkCaret())
            {
                // A new query keeps the physical endpoint. Only an unchanged query may reuse its
                // projected hay offset: formatting and special codes can project different lengths.
                if (_bodyFindCueEndpoint is not { } endpoint || !BodyFindCueCurrent(endpoint)) return false;
                source = endpoint.Last.Source;
                bodyOffset = cue.Match.EndOffset;
                if (Equals(cue.Request, request))
                {
                    var current = FindReplaceBodyPlanner.FindNextOrdered(_doc, request, cue.Match.Block,
                        endpoint.First.Source, cue.Match.Start)?.Nested;
                    if (current is null || current.Flow != cue.Match.Flow || current.Segment != cue.Match.Segment
                        || current.HayStart != cue.Match.HayStart || current.HayLength != cue.Match.HayLength
                        || !ReferenceEquals(current.SourceLastParagraph, source)) return false;
                    resume = cue.Resume;
                }
            }
            else if (_cellCaret is { } cell)
            {
                source = GetCellParagraph(cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx);
                if (source is null || !TryMapCellFindBoundary(cell.TableBlock, cell.Row, cell.Col,
                        cell.ParaIdx, cell.Offset, false, out bodyOffset)) return false;
            }
            else if (_caret.Block >= 0 && _caret.Block < _doc.Blocks.Count)
                source = _doc.Blocks[_caret.Block] as Paragraph;
            body = FindReplaceBodyPlanner.FindNextOrdered(_doc, request, _caret.Block, source, bodyOffset, visitedMark, resumeNested: resume);
            if (body is null) header = Header();
            if (body is null && header is null)
                body = FindReplaceBodyPlanner.FindNextOrdered(_doc, request, _caret.Block, source, bodyOffset, visitedMark, wrapped: true, resumeNested: resume);
        }
        FindNestedMatch = null;
        if (body?.Nested is { } nestedMatch)
        {
            _bodyFindCueEndpoint = null;
            if (TrySelectBodyNestedFind(request, nestedMatch)) return true;
            if (_laidOutWidth < 0) Relayout(FallbackWidth);
            var first = _bodyNestedRegions.Select(region => region.Target)
                .FirstOrDefault(target => ReferenceEquals(target.Source, nestedMatch.SourceFirstParagraph));
            var last = _bodyNestedRegions.Select(region => region.Target)
                .FirstOrDefault(target => ReferenceEquals(target.Source, nestedMatch.SourceLastParagraph));
            ClearBodyNestedCaret();
            ShowFindNestedMatch(request, nestedMatch, nestedMatch.End);
            if (first is not null && last is not null && BodyNestedCurrent(first) && BodyNestedCurrent(last))
                _bodyFindCueEndpoint = CaptureBodyFindCueEndpoint(_findNested!, first, last);
            return true;
        }
        if ((body?.Ordinary ?? header) is not { } found) return false;
        ClearBodyNestedCaret();
        _bodyFindCueEndpoint = null;
        _findNested = null;
        if (!SelectFindReplaceMatch(found)) return false;
        if (body is not null) SetFindNavigationBeginningMark(body.BeginningMarkRunIndex);
        Focus(); InvalidateVisual(); ScrollToCaretRequested?.Invoke();
        return true;
    }
}
