using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record NativeNoteFontRange(NoteStoryOwner Owner, NoteParagraphAddress Address,
        NativeNoteParagraph? NativeTarget, object BindingIdentity, int From, int To, string SourceText,
        NoteTextPoint? InsertionPoint = null);

    private FontTarget? ResolveNativeNoteFontTarget()
    {
        // A live note never falls through to the retained body/table caret. A projected literal
        // insertion point carries pending formatting only; selected edits keep their typed plan.
        if (!TryLiveNoteTarget(out var owner, out var address, out var display, out var start, out var end, allowTrackedLiteral: true)
            || !TryNotePoint(display, start, out var from)
            || !TryNotePoint(display, end, out var to) || !NoteSelectionIsLiteral(display, start, end, from, to)
            || !NoteContentInputAllowed(display.Model, from)
            || !NoteLiteralEditPlanner.TryOffset(display.Model, from, out var rawStart)
            || !NoteLiteralEditPlanner.TryOffset(display.Model, to, out var rawEnd)) return null;
        var collapsed = start == end;
        // Recursive native-note insertion still has no pending named-style source authority.
        if (collapsed && HasNativeNoteCaret) return null;
        var range = new NativeNoteFontRange(owner, address, display.NoteTarget, _caretBindingIdentity,
            rawStart, rawEnd, display.Model.PlainText, collapsed ? from : null);
        object key = collapsed ? (object)(address.Paragraph, from.SourceRun, from.RunIndex, from.Offset) : address;
        return NativeNoteFontRangeIsCurrent(range)
            ? new(FontOwner.Note, _doc, key, [], collapsed, address.Paragraph, rawStart, Note: range) : null;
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
            if (range.InsertionPoint is { } point) return NativeNoteFontInsertionIsCurrent(range, point);
            return NoteEditorPlanner.FormatLiteral(range.Address, range.From, range.To,
                static formatting => formatting, CharacterStyleUpdate.Preserve)?.IsAvailable == true;
        }
        catch (InvalidOperationException) { return false; }
    }

    private bool NativeNoteFontInsertionIsCurrent(NativeNoteFontRange range, NoteTextPoint point)
    {
        var paragraph = range.Address.Paragraph;
        if (HasNativeNoteCaret || range.From != range.To || point.AfterAtomic
            || !RestrictEditingEnforcementPolicy.From(range.Owner.Document.Protection, range.Owner.Document.MarkedAsFinal)
                .Allows(RestrictEditingOperationKind.BodyFormatting)
            || !TryLiveNoteTarget(out _, out var current, out var display, out var start, out var end, allowTrackedLiteral: true)
            || start != end || !ReferenceEquals(current.Paragraph, paragraph)
            || !TryNotePoint(display, start, out var actual) || actual != point
            || !NoteLiteralEditPlanner.TryOffset(paragraph, point, out var offset) || offset != range.From
            || ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl)) return false;
        if (point.SourceRun is { } run && (StoryParagraphRunEditPlanner.IsAtomic(run)
            || run.Revision is not (RevisionKind.None or RevisionKind.Inserted) || run.NestedRevision is not null || run.MoveRevisionId is not null
            || run.Control?.Kind is not null and not (ContentControlKind.PlainText or ContentControlKind.RichText)
            || ContentControlInteractionPlanner.IsContentControlLocked(run.Control))) return false;
        foreach (var step in range.Address.Container.Path)
            if (ContentControlInteractionPlanner.IsBlockContentControlLocked(step.Table.BlockContentControl)
                || ContentControlInteractionPlanner.IsContentControlLocked(step.Row.RowContentControl?.Properties)
                || ContentControlInteractionPlanner.IsContentControlLocked(step.Cell.CellContentControl?.Properties)) return false;
        return true;
    }
}
