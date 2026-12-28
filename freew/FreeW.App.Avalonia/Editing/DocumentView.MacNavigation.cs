using Avalonia.Input;

namespace FreeW.App.Avalonia.Editing;

internal enum MacBodyNavigationIntent
{
    None,
    Word,
    LineStart,
    LineEnd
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
                _ => MacBodyNavigationIntent.None
            };

        return MacBodyNavigationIntent.None;
    }

    private bool TryHandleMacBodyNavigation(KeyEventArgs e)
    {
        if (e.Handled || _shapeCaret is not null || _nestedCaret is not null
            || ActiveTableDocumentEdgeSelection is not null)
            return false;

        var intent = PlanMacBodyNavigation(OperatingSystem.IsMacOS(), e.Key, e.KeyModifiers);
        if (intent == MacBodyNavigationIntent.None)
            return false;

        var extend = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        var deleting = e.Key is Key.Back or Key.Delete;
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
