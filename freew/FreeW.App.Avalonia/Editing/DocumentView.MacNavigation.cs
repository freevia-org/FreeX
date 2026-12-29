using Avalonia.Input;

namespace FreeW.App.Avalonia.Editing;

internal enum MacBodyNavigationIntent
{
    None,
    Word,
    LineStart,
    LineEnd,
    DocumentStart,
    DocumentEnd
}

public sealed partial class DocumentView
{
    internal static MacBodyNavigationIntent PlanMacBodyNavigation(
        bool isMacOS, Key key, KeyModifiers modifiers)
    {
        if (!isMacOS) return MacBodyNavigationIntent.None;

        var withoutShift = modifiers & ~KeyModifiers.Shift;
        if (withoutShift == KeyModifiers.Alt
            && (key is Key.Left or Key.Right
                || modifiers == KeyModifiers.Alt && key is Key.Back or Key.Delete))
            return MacBodyNavigationIntent.Word;

        if (withoutShift == KeyModifiers.Meta)
            return key switch
            {
                Key.Left => MacBodyNavigationIntent.LineStart,
                Key.Right => MacBodyNavigationIntent.LineEnd,
                Key.Up => MacBodyNavigationIntent.DocumentStart,
                Key.Down => MacBodyNavigationIntent.DocumentEnd,
                _ => MacBodyNavigationIntent.None
            };

        return MacBodyNavigationIntent.None;
    }

    private bool TryHandleMacBodyNavigation(KeyEventArgs e)
    {
        if (e.Handled || ActiveTableDocumentEdgeSelection is not null)
            return false;

        var intent = PlanMacBodyNavigation(OperatingSystem.IsMacOS(), e.Key, e.KeyModifiers);
        if (intent == MacBodyNavigationIntent.None)
            return false;

        var extend = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        var deleting = e.Key is Key.Back or Key.Delete;
        if (intent is MacBodyNavigationIntent.DocumentStart or MacBodyNavigationIntent.DocumentEnd)
        {
            // Cell and nested-table selections have their own caret witnesses. Leave those
            // paths to their existing handlers until they can extend across stories safely.
            if (_nestedCaret is not null || _cellCaret is not null)
                return false;

            var toStart = intent == MacBodyNavigationIntent.DocumentStart;
            if (_shapeCaret is not null)
                SetShapeTextEdge(toStart, extend, wholeStory: true);
            else if (_hfCaret is not null)
                HfMoveToStoryEdge(toStart, extend);
            else
                return MoveCaretToDocumentEdge(!toStart, extend);
            return true;
        }
        if (_nestedCaret is { } nested)
        {
            if (deleting && IsEditingLocked)
                return true;
            if (intent == MacBodyNavigationIntent.Word)
                return HandleNestedKey(e, wordGesture: true);

            if (ResolveNestedParagraph(nested) is null)
                return true;
            var toStart = intent == MacBodyNavigationIntent.LineStart;
            if (FindNestedCaretStop(nested) is { } currentLine)
            {
                var stops = _nestedCaretStops.Where(stop => stop.Block == currentLine.Block
                    && stop.Address == currentLine.Address && ReferenceEquals(stop.Paragraph, currentLine.Paragraph)
                    && Math.Abs(stop.Caret.Y - currentLine.Caret.Y) < 0.5);
                var edge = toStart ? stops.MinBy(stop => stop.Offset) : stops.MaxBy(stop => stop.Offset);
                if (edge is not null)
                {
                    _nestedPendingFormat = null;
                    MoveNestedTo(edge, extend);
                    InvalidateVisual();
                    CaretMoved?.Invoke();
                    return true;
                }
            }
            return true;
        }
        if (_shapeCaret is not null)
        {
            if (intent != MacBodyNavigationIntent.Word)
                SetShapeTextEdge(intent == MacBodyNavigationIntent.LineStart, extend, wholeStory: false);
            else if (!deleting)
                MoveShapeTextCaret(e.Key == Key.Left ? -1 : 1, extend, word: true);
            else if (!IsEditingLocked)
            {
                if (CurrentShapeTextSelection is null)
                    MoveShapeTextCaret(e.Key == Key.Back ? -1 : 1, extend: true, word: true);
                if (CurrentShapeTextSelection is not null)
                    DeleteShapeText(e.Key == Key.Back);
            }
            return true;
        }
        if (_hfCaret is not null)
        {
            if (intent == MacBodyNavigationIntent.Word)
            {
                if (!deleting || !IsEditingLocked)
                    HfWordGesture(e.Key, extend);
            }
            else
            {
                var toStart = intent == MacBodyNavigationIntent.LineStart;
                if (!TryMoveHfVisualEdge(toStart, extend))
                    HfMoveToParagraphEdge(toStart, extend);
            }
            return true;
        }

        if (_cellCaret is { } cell)
        {
            if (GetCellParagraph(cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx) is null)
                return false;
        }
        else if (CurrentParagraph() is null)
            return false;

        switch (intent)
        {
            case MacBodyNavigationIntent.Word:
                if (IsEditingLocked && deleting)
                    return true;
                return TryHandleBodyWordGesture(e.Key, extend);
            case MacBodyNavigationIntent.LineStart:
            case MacBodyNavigationIntent.LineEnd:
                MoveToLineEdge(intent == MacBodyNavigationIntent.LineStart, extend);
                return true;
            default:
                return false;
        }
    }
}
