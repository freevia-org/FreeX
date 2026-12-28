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
        if (e.Handled || _hfCaret is not null || _shapeCaret is not null
            || _cellCaret is not null || _nestedCaret is not null
            || ActiveTableDocumentEdgeSelection is not null || CurrentParagraph() is null)
            return false;

        var intent = PlanMacBodyNavigation(OperatingSystem.IsMacOS(), e.Key, e.KeyModifiers);
        var extend = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        switch (intent)
        {
            case MacBodyNavigationIntent.Word:
                if (IsEditingLocked && e.Key is Key.Back or Key.Delete)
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
