using System.Globalization;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Supported edits stay strictly inside a single ordinary run. Replacing the run
    // at its existing index preserves run-relative permission and bookmark markers.
    // Other operations and stories retain their existing protection policy.
    private bool TryEditPermissionRange(string? text, bool? deleteBackward = null, bool selectionOnly = false)
    {
        var policy = RestrictEditingPolicy;
        if (policy.IsMarkedAsFinal || policy.Protection.Mode != ProtectionMode.ReadOnly
            || TrackChangesEnabled || text is null
            || text.Length == 0 && deleteBackward is null && !selectionOnly
            || text.Any(char.IsControl) || !IsWellFormedUtf16(text)
            || _cellCaret is not null || _nestedCaret is not null || _hfCaret is not null
            || _shapeCaret is not null || CurrentShapeTextSelection is not null
            || IsWholeBodyTableSelection || IsTableBoundaryBodySelection
            || ActiveTableDocumentEdgeSelection is not null || _pendingRunFmt is not null
            || _caret.Block < 0 || _caret.Block >= _doc.Blocks.Count)
            return false;

        // A table or another story cannot be flattened into the root paragraph sequence:
        // doing so could pair permission markers across unrelated content.
        if (_doc.Blocks.Any(block => block is not Paragraph { BlockContentControl: null }))
            return false;
        var paragraphs = _doc.Blocks.Cast<Paragraph>().ToArray();
        var paragraph = paragraphs[_caret.Block];
        if (paragraph.SpanningFieldStart is not null || paragraph.SpanningFieldOwner is not null
            || paragraph.EndsSpanningField || !paragraph.Runs.All(IsPermissionPlainRun))
            return false;

        DocPosition startPosition, endPosition;
        if (NormalizedSelection() is { } selection)
        {
            startPosition = selection.Start;
            endPosition = selection.End;
            if (startPosition.Block != endPosition.Block)
                return false;
        }
        else
        {
            if (selectionOnly)
                return false;
            startPosition = endPosition = _caret;
            if (deleteBackward is { } backward)
            {
                var plain = paragraph.PlainText;
                if (_caret.Offset < 0 || _caret.Offset > plain.Length)
                    return false;
                if (backward)
                    startPosition = new DocPosition(_caret.Block, DocumentTextElements.Previous(plain, _caret.Offset));
                else
                    endPosition = new DocPosition(_caret.Block, DocumentTextElements.Next(plain, _caret.Offset));
            }
            else if (text.Length == 0)
                return false;
        }
        if (deleteBackward is not null || selectionOnly)
        {
            if (startPosition == endPosition || text.Length != 0)
                return false;
        }

        var planner = PermissionRangeEditPlanner.Build(paragraphs);
        if (!planner.ContainsMutation(new(startPosition.Block, startPosition.Offset),
                new(endPosition.Block, endPosition.Offset)))
            return false;

        var start = 0;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            var end = start + run.Text.Length;
            if (start < startPosition.Offset && endPosition.Offset < end
                && startPosition.Offset <= endPosition.Offset)
            {
                var localStart = startPosition.Offset - start;
                var localEnd = endPosition.Offset - start;
                // Exact run boundaries are ambiguous with respect to marker affinity.
                // Neither endpoint may split a Unicode text element.
                var elements = StringInfo.ParseCombiningCharacters(run.Text);
                if (Array.BinarySearch(elements, localStart) < 0 || Array.BinarySearch(elements, localEnd) < 0)
                    return false;
                var replacement = RevisionEditPlanner.CloneRunWithText(
                    run, run.Text.Remove(localStart, localEnd - localStart).Insert(localStart, text));
                var block = startPosition.Block;
                _bus.EndTypingGroup();
                _bus.Execute(new ReplaceParagraphRunsCommand(block, p => p.Runs[index] = replacement));
                _caret = new DocPosition(block, startPosition.Offset + text.Length);
                _selectionAnchor = _caret;
                return true;
            }
            start = end;
        }
        return false;
    }

    private static bool IsPermissionPlainRun(Run run) =>
        !RevisionEditPlanner.RunCarriesNonTextContent(run)
        && run.PositionalTab is null && run.Citation is null
        && run.FootnoteId is null && run.EndnoteId is null && !run.IsCommentReference
        && !run.IsPageBreak && !run.IsColumnBreak && run.Revision == RevisionKind.None
        && run.FormatRevision is null && run.NestedRevision is null && run.MoveRevisionId is null
        && run.CommentId is null && run.InlineCustomXml is null && run.SmartTag is null
        && run.BidiScope is null && run.BidiOriginalRtl is null && !run.Formatting.Hidden
        && run.HyperlinkUrl is null && run.HyperlinkAnchor is null;

    private static bool IsWellFormedUtf16(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]))
            {
                if (++i >= text.Length || !char.IsLowSurrogate(text[i]))
                    return false;
            }
            else if (char.IsLowSurrogate(text[i]))
                return false;
        }
        return true;
    }
}
