using FreeW.Core.Model;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Ephemeral dialog intent only. Neither this native selection stamp nor a renderer callback is
    // passed to the accepted history command: existing Review methods construct pure model payloads.
    internal sealed record CommentTextInvocation(ExternalMutationInvocation Source, object NativeSelection,
        bool IsReply, Paragraph? Paragraph, int BlockIndex, int Start, int End, int? ThreadId, Comment? Thread);

    private bool IsBodyCommentTextContext => !HasNativeNoteCaret
        && _cellCaret is null && _hfCaret is null && _shapeCaret is null
        && _bodyNestedCaret is null && !CurrentFindNestedCueIsActive();

    internal CommentTextInvocation? CaptureCommentTextInvocation(bool reply, out bool missingTarget)
    {
        missingTarget = false;
        if (!IsBodyCommentTextContext) return null;
        var source = CaptureExternalMutationInvocation();
        var operation = reply ? RestrictEditingOperationKind.CommentReply : RestrictEditingOperationKind.CommentInsert;
        if (source is null || !AllowsRestrictEditingOperation(operation)) return null;
        var selection = CaptureClipboardSelectionStamp(); // No clipboard I/O or body-edit permission gate.
        if (reply)
        {
            if (CommentIdAtCaret() is not { } id || !source.Document.Comments.TryGetValue(id, out var thread))
            { missingTarget = true; return null; }
            return new(source, selection, true, null, -1, 0, 0, id, thread);
        }

        // The existing New Comment producer supports a body paragraph, not a stale outer body caret
        // underneath a different active text story. Its range rules remain identical to AddComment.
        var range = NormalizedSelection();
        int block, start, end;
        if (range is { } selected && selected.Start.Block == selected.End.Block && selected.Start.Offset != selected.End.Offset)
            (block, start, end) = (selected.Start.Block, selected.Start.Offset, selected.End.Offset);
        else (block, start, end) = (_caret.Block, 0, int.MaxValue);
        if (source.Document.Blocks.ElementAtOrDefault(block) is not Paragraph paragraph
            || !IsPlainTextEditable(paragraph) || ParaCells(paragraph).Count == 0) return null;
        return new(source, selection, false, paragraph, block, start, end, null, null);
    }

    internal bool IsCommentTextInvocationCurrent(CommentTextInvocation invocation, bool afterOwnMutation = false)
    {
        var operation = invocation.IsReply ? RestrictEditingOperationKind.CommentReply : RestrictEditingOperationKind.CommentInsert;
        return IsBodyCommentTextContext && IsExternalMutationInvocationCurrent(invocation.Source, requireUnchangedSource: !afterOwnMutation)
            && (afterOwnMutation || MatchesClipboardSelectionStamp(invocation.NativeSelection))
            && ReferenceEquals(_editingSession.Document, invocation.Source.Document) && AllowsRestrictEditingOperation(operation);
    }

    internal bool ApplyCommentTextInvocation(CommentTextInvocation invocation, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || !IsCommentTextInvocationCurrent(invocation)) return false;
        var identity = CurrentCommentIdentity();
        if (invocation.IsReply)
        {
            if (invocation.ThreadId is not { } id || !invocation.Source.Document.Comments.TryGetValue(id, out var current)
                || !ReferenceEquals(current, invocation.Thread)) return false;
            return _editingSession.Review.TryReplyToComment(id, text, identity.Author, identity.Initials);
        }
        if (!ReferenceEquals(invocation.Source.Document.Blocks.ElementAtOrDefault(invocation.BlockIndex), invocation.Paragraph)
            || invocation.Paragraph is null || !IsPlainTextEditable(invocation.Paragraph)) return false;
        return _editingSession.Review.TryAddComment(invocation.BlockIndex, invocation.Start, invocation.End,
            text, identity.Author, identity.Initials) is not null;
    }
}
