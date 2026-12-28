using System.Globalization;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // This first supported operation is a collapsed insertion strictly inside an ordinary
    // run of a root-body paragraph. Replacing the run at its existing index preserves the
    // run-relative permission and bookmark markers. Other operations retain their policy.
    private bool TryInsertPermissionRangeText(string? text)
    {
        var policy = RestrictEditingPolicy;
        if (policy.IsMarkedAsFinal || policy.Protection.Mode != ProtectionMode.ReadOnly
            || TrackChangesEnabled || string.IsNullOrEmpty(text)
            || text.Any(char.IsControl) || !IsWellFormedUtf16(text)
            || _cellCaret is not null || _nestedCaret is not null || _hfCaret is not null
            || _shapeCaret is not null || CurrentShapeTextSelection is not null
            || IsWholeBodyTableSelection || IsTableBoundaryBodySelection
            || ActiveTableDocumentEdgeSelection is not null || NormalizedSelection() is not null
            || _pendingRunFmt is not null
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

        var position = new PermissionTextPosition(_caret.Block, _caret.Offset);
        var planner = PermissionRangeEditPlanner.Build(paragraphs);
        if (!planner.ContainsMutation(position, position))
            return false;

        var start = 0;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            var end = start + run.Text.Length;
            if (start < _caret.Offset && _caret.Offset < end)
            {
                var local = _caret.Offset - start;
                // Do not split a Unicode text element. Exact run boundaries are ambiguous
                // with respect to marker affinity and are deliberately left unsupported.
                if (Array.BinarySearch(StringInfo.ParseCombiningCharacters(run.Text), local) < 0)
                    return false;
                var replacement = RevisionEditPlanner.CloneRunWithText(run, run.Text.Insert(local, text));
                var block = _caret.Block;
                var offset = _caret.Offset;
                _bus.EndTypingGroup();
                _bus.Execute(new ReplaceParagraphRunsCommand(block, p => p.Runs[index] = replacement));
                _caret = new DocPosition(block, offset + text.Length);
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
