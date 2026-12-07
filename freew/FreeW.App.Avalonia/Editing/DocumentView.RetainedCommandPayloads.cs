using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private UnicodeDeletionEdit CaptureUnicodeDeletion(TextElementDeletionRange range)
    {
        var tracked = TrackChangesEnabled;
        return new(range, tracked, RevisionAuthor, tracked ? _editingSession.RevisionDateXmlForEdit() : null);
    }

    // History retains the accepted source operation, not the renderer's current policy or its
    // initial caret-placement closure. The same captured options are used on every Redo.
    private sealed class UnicodeDeletionEdit(TextElementDeletionRange range, bool tracked, string author, string? date)
    {
        public RevisionEditPlanner.DeleteResult Result { get; private set; }
        public void Apply(Paragraph paragraph) =>
            Result = TextElementDeletionPlanner.Apply(paragraph, range, tracked, author, date);
    }

    // The source rebuild must not retain FontSpan, whose acquisition-only Read/Allowed callbacks
    // refer to a native editor. Its transform and scalar range belong to the accepted edit.
    private sealed class FontRangeEdit(int start, int end, Func<RunFormatting, RunFormatting> transform)
    {
        public void Apply(Paragraph paragraph)
        {
            var clone = DocumentModelCloner.CloneParagraphTextRange(paragraph, start, end,
                RevisionClonePolicy.Preserve, transform, preserveUnselectedText: true);
            paragraph.Runs.Clear(); paragraph.Runs.AddRange(clone.Runs);
            paragraph.BookmarkBoundaries.Clear(); paragraph.BookmarkBoundaries.AddRange(clone.BookmarkBoundaries);
        }
    }

    private sealed class FontParagraphResolver(TextDocument document, ParagraphFormattingTarget owner)
    {
        public Paragraph? Resolve(TextDocument current) =>
            ReferenceEquals(current, document) && owner.IsCurrent ? owner.Paragraph : null;
    }

    private static ParagraphFormattingTarget FontSourceOwner(FontSpan span) => span.SourceOwner
        ?? throw new InvalidOperationException("The font edit requires an authored paragraph owner.");
}
