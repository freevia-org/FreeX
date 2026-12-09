using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record NativeNoteFontRange(NativeNoteParagraph Target, int From, int To, string SourceText);

    private FontTarget? ResolveNativeNoteFontTarget()
    {
        // A live native note never falls through to the retained body/table caret. This first
        // adapter formats selected literal content; collapsed insertion and selected atomic
        // field/mark formatting require their own explicit source-affinity operation.
        if (!TryLiveNoteTarget(out _, out _, out var display, out var start, out var end, allowTrackedLiteral: true) || start == end
            || display.NoteTarget is not { } target || !TryNotePoint(display, start, out var from)
            || !TryNotePoint(display, end, out var to) || !NoteSelectionIsLiteral(display, start, end, from, to)
            || !NoteContentInputAllowed(display.Model, from)
            || !NoteLiteralEditPlanner.TryOffset(display.Model, from, out var rawStart)
            || !NoteLiteralEditPlanner.TryOffset(display.Model, to, out var rawEnd)) return null;
        var range = new NativeNoteFontRange(target, rawStart, rawEnd, display.Model.PlainText);
        return NativeNoteFontRangeIsCurrent(range)
            ? new(FontOwner.Note, _doc, target.Address, [], false, display.Model, rawStart, Note: range) : null;
    }

    private bool NativeNoteFontRangeIsCurrent(NativeNoteFontRange range)
    {
        if (!NativeNoteTargetIsCurrent(range.Target)
            || range.SourceText != range.Target.Address.Paragraph.PlainText) return false;
        try
        {
            return NoteEditorPlanner.FormatLiteral(range.Target.Address, range.From, range.To,
                static formatting => formatting, CharacterStyleUpdate.Preserve)?.IsAvailable == true;
        }
        catch (InvalidOperationException) { return false; }
    }
}
