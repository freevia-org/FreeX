using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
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
                    || !TryMapCellFindBoundary(BodyNestedKeyboardParagraph(nested.Target), nested.Offset, false, out bodyOffset)) return false;
                source = nested.Target.Source;
            }
            else if (CurrentFindNested(request) is { } cue)
            {
                source = cue.Match.SourceLastParagraph;
                bodyOffset = cue.Match.EndOffset;
                resume = cue.Resume;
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
            if (TrySelectBodyNestedFind(request, nestedMatch)) return true;
            ClearBodyNestedCaret();
            ShowFindNestedMatch(request, nestedMatch, nestedMatch.End);
            return true;
        }
        if ((body?.Ordinary ?? header) is not { } found) return false;
        ClearBodyNestedCaret();
        _findNested = null;
        if (!SelectFindReplaceMatch(found)) return false;
        Focus(); InvalidateVisual(); ScrollToCaretRequested?.Invoke();
        return true;
    }
}
