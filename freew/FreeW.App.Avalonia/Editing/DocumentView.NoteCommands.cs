using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record NativeNoteFontRange(NoteStoryOwner Owner, NoteParagraphAddress Address,
        NativeNoteParagraph? NativeTarget, object BindingIdentity, int From, int To, string SourceText);

    private FontTarget? ResolveNativeNoteFontTarget()
    {
        // A live native note never falls through to the retained body/table caret. This first
        // adapter formats selected literal content; collapsed insertion and selected atomic
        // field/mark formatting require their own explicit source-affinity operation.
        if (!TryLiveNoteTarget(out var owner, out var address, out var display, out var start, out var end, allowTrackedLiteral: true) || start == end
            || !TryNotePoint(display, start, out var from)
            || !TryNotePoint(display, end, out var to) || !NoteSelectionIsLiteral(display, start, end, from, to)
            || !NoteContentInputAllowed(display.Model, from)
            || !NoteLiteralEditPlanner.TryOffset(display.Model, from, out var rawStart)
            || !NoteLiteralEditPlanner.TryOffset(display.Model, to, out var rawEnd)) return null;
        var range = new NativeNoteFontRange(owner, address, display.NoteTarget, _caretBindingIdentity,
            rawStart, rawEnd, display.Model.PlainText);
        return NativeNoteFontRangeIsCurrent(range)
            ? new(FontOwner.Note, _doc, address, [], false, address.Paragraph, rawStart, Note: range) : null;
    }

    private bool NativeNoteFontRangeIsCurrent(NativeNoteFontRange range)
    {
        if (!ReferenceEquals(range.BindingIdentity, _caretBindingIdentity) || !IsLiveNoteBindingCurrent
            || !range.Address.IsCurrent || range.NativeTarget is { } native && !NativeNoteTargetIsCurrent(native)
            || range.SourceText != range.Address.Paragraph.PlainText) return false;
        try
        {
            if (CurrentNoteOwner() is not { } current || !ReferenceEquals(current.Document, range.Owner.Document)
                || current.Id != range.Owner.Id || current.IsFootnote != range.Owner.IsFootnote) return false;
            return NoteEditorPlanner.FormatLiteral(range.Address, range.From, range.To,
                static formatting => formatting, CharacterStyleUpdate.Preserve)?.IsAvailable == true;
        }
        catch (InvalidOperationException) { return false; }
    }
}
