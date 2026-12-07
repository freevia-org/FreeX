using FreeW.Core.Model;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Ephemeral dialog intent only. Neither this native selection stamp nor a renderer callback is
    // passed to the accepted history command: existing Review methods construct pure model payloads.
    internal sealed record CommentTextInvocation(ExternalMutationInvocation Source, object NativeSelection,
        bool IsReply, Paragraph? Paragraph, int BlockIndex, int Start, int End, int? ThreadId, Comment? Thread, ParagraphFormattingTarget? SourceOwner);

    private bool IsCommentTextContext(bool reply) => !HasNativeNoteCaret
        && (reply || _cellCaret is null) && _hfCaret is null && _shapeCaret is null
        && _bodyNestedCaret is null && !CurrentFindNestedCueIsActive();

    internal CommentTextInvocation? CaptureCommentTextInvocation(bool reply, out bool missingTarget)
    {
        missingTarget = false;
        if (!IsCommentTextContext(reply)) return null;
        var source = CaptureExternalMutationInvocation();
        var operation = reply ? RestrictEditingOperationKind.CommentReply : RestrictEditingOperationKind.CommentInsert;
        if (source is null || !AllowsRestrictEditingOperation(operation)) return null;
        var selection = CaptureClipboardSelectionStamp(); // No clipboard I/O or body-edit permission gate.
        if (reply)
        {
            ParagraphFormattingTarget target;
            int offset;
            if (_cellCaret is { } cell)
            {
                if (GetCellParagraph(cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx) is not { } cellParagraph) return null;
                target = ParagraphFormattingTarget.ForCell(source.Document, cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx, cellParagraph);
                offset = cell.Offset;
            }
            else
            {
                if (source.Document.Blocks.ElementAtOrDefault(_caret.Block) is not Paragraph bodyParagraph) return null;
                target = ParagraphFormattingTarget.ForBody(source.Document, _caret.Block, bodyParagraph);
                offset = _caret.Offset;
            }
            // Resolve once using the existing body/flat-cell reply policy. Ownership is independent
            // of CanFormat, because CommentsOnly intentionally allows replying without body edits.
            if (CommentIdInParagraphAtOffset(target.Paragraph, offset) is not { } id
                || !source.Document.Comments.TryGetValue(id, out var thread))
            { missingTarget = true; return null; }
            return new(source, selection, true, target.Paragraph, -1, 0, 0, id, thread, target);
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
        return new(source, selection, false, paragraph, block, start, end, null, null,
            ParagraphFormattingTarget.ForBody(source.Document, block, paragraph));
    }

    internal bool IsCommentTextInvocationCurrent(CommentTextInvocation invocation, bool afterOwnMutation = false)
    {
        var operation = invocation.IsReply ? RestrictEditingOperationKind.CommentReply : RestrictEditingOperationKind.CommentInsert;
        return IsCommentTextContext(invocation.IsReply) && invocation.SourceOwner?.IsCurrent != false
            && IsExternalMutationInvocationCurrent(invocation.Source, requireUnchangedSource: !afterOwnMutation)
            && (afterOwnMutation || MatchesClipboardSelectionStamp(invocation.NativeSelection))
            && ReferenceEquals(_editingSession.Document, invocation.Source.Document) && AllowsRestrictEditingOperation(operation)
            && (!invocation.IsReply || invocation.ThreadId is { } id
                && invocation.Source.Document.Comments.TryGetValue(id, out var thread) && ReferenceEquals(thread, invocation.Thread));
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
