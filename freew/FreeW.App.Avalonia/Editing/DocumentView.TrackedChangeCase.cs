using System.Globalization;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // A case change replaces text, so tracked mode must retain the old text as a
    // deletion and insert the new text. Plan the entire selection before editing.
    private void ApplyTrackedChangeCase(DocPosition start, DocPosition end, CaseKind kind)
    {
        if (_cellCaret is not null || _nestedCaret is not null || _shapeCaret is not null
            || CurrentShapeTextSelection is not null || IsWholeBodyTableSelection
            || IsTableBoundaryBodySelection || ActiveTableDocumentEdgeSelection is not null
            || start.Block < 0 || end.Block >= _doc.Blocks.Count || start.Block > end.Block)
            return;

        var author = string.IsNullOrWhiteSpace(RevisionAuthor) ? "FreeW User" : RevisionAuthor.Trim();
        var date = _editingSession.RevisionDateXmlForEdit();
        var commands = new List<IDocumentCommand>();

        for (var index = start.Block; index <= end.Block; index++)
        {
            // Structural and pre-existing revision ownership needs a separate workflow.
            // In particular, permission boundaries are run-indexed and cannot be shifted
            // by the revision planner's run splitting.
            if (_doc.Blocks[index] is not Paragraph paragraph || !IsEditable(paragraph)
                || paragraph.BlockContentControl is not null
                || paragraph.SpanningFieldStart is not null || paragraph.SpanningFieldOwner is not null
                || paragraph.EndsSpanningField || paragraph.BookmarkBoundaries.Count != 0
                || paragraph.BookmarkNames.Count != 0 || paragraph.PermissionBoundaries.Count != 0
                || paragraph.MarkRevision != RevisionKind.None
                || paragraph.Runs.Any(run => !IsTrackedCasePlainRun(run)))
                return;

            var text = paragraph.PlainText;
            var from = index == start.Block ? start.Offset : 0;
            var to = index == end.Block ? end.Offset : text.Length;
            if (from < 0 || to < from || to > text.Length || !IsWellFormedUtf16(text))
                return;
            var boundaries = StringInfo.ParseCombiningCharacters(text).ToHashSet();
            bool Boundary(int offset) => offset == text.Length || boundaries.Contains(offset);
            if (!Boundary(from) || !Boundary(to))
                return;

            var original = text[from..to];
            var transformed = ChangeCase.Apply(original, kind);
            if (transformed.Length != original.Length || !IsWellFormedUtf16(transformed))
                return;
            if (original == transformed)
                continue;
            var transformedBoundaries = StringInfo.ParseCombiningCharacters(transformed).ToHashSet();

            var edits = new List<(int Start, int Length, Run Insertion)>();
            var offset = 0;
            foreach (var run in paragraph.Runs)
            {
                var runStart = offset;
                var runEnd = offset += run.Text.Length;
                var lo = Math.Max(from, runStart);
                var hi = Math.Min(to, runEnd);
                if (hi <= lo)
                    continue;
                if (!Boundary(lo) || !Boundary(hi)
                    || lo - from != transformed.Length && !transformedBoundaries.Contains(lo - from)
                    || hi - from != transformed.Length && !transformedBoundaries.Contains(hi - from))
                    return;
                var replacement = transformed.Substring(lo - from, hi - lo);
                if (replacement == text.Substring(lo, hi - lo))
                    continue;

                var insertion = RevisionEditPlanner.CloneRunWithText(run, replacement);
                insertion.Revision = RevisionKind.Inserted;
                insertion.RevisionAuthor = author;
                insertion.RevisionDateXml = date;
                edits.Add((lo, hi - lo, insertion));
            }

            if (edits.Count == 0)
                continue;
            commands.Add(new ReplaceParagraphRunsCommand(index, target =>
            {
                // Work backwards so retained deletions and insertions cannot shift
                // the offsets of earlier source runs.
                for (var i = edits.Count - 1; i >= 0; i--)
                {
                    var edit = edits[i];
                    RevisionEditPlanner.DeleteRangeAsRevision(target, edit.Start, edit.Start + edit.Length, author, date);
                    RevisionEditPlanner.InsertRunAtOffset(target, edit.Start,
                        RevisionEditPlanner.CloneRunWithText(edit.Insertion, edit.Insertion.Text));
                }
            }));
        }

        if (commands.Count > 0)
            DocumentUndoGroupExecutor.Execute(_bus, commands, "Change Case");
    }

    private static bool IsTrackedCasePlainRun(Run run) =>
        !RevisionEditPlanner.RunCarriesNonTextContent(run)
        && run.PositionalTab is null && run.Citation is null
        && run.FootnoteId is null && run.EndnoteId is null && !run.IsCommentReference
        && run.CommentId is null && !run.IsPageBreak && !run.IsColumnBreak
        && run.Revision == RevisionKind.None && run.FormatRevision is null
        && run.NestedRevision is null && run.MoveRevisionId is null
        && run.InlineCustomXml is null && run.SmartTag is null
        && run.BidiScope is null && run.BidiOriginalRtl is null && !run.Formatting.Hidden;
}
