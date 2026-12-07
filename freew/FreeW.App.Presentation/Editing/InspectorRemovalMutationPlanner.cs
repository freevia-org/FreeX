using Free.Shared.Opc;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>Pure effect check for the inspector's existing direct-removal policy. Inspection counts
/// are display summaries: whitespace properties and unlisted anchor runs can still be changed.</summary>
public static class InspectorRemovalMutationPlanner
{
    public static bool HasEffect(TextDocument document, InspectorRemovalDecision decision)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!decision.Any) return false;
        if (decision.Properties && document.Properties.ToCoreProperties() != new CoreDocumentProperties()) return true;
        if (decision.Comments && (document.Comments.Count != 0 || AnchorParagraphs(document)
            .Any(paragraph => paragraph.Runs.Any(run => run.CommentId is not null || run.IsCommentReference)))) return true;
        if (decision.Revisions && TrackChanges.HasResolvableRevisions(document, accept: true)) return true;
        return decision.Bookmarks && BodyParagraphs(document).Any(paragraph =>
            paragraph.BookmarkNames.Count != 0 || paragraph.Runs.Any(run => run.HyperlinkAnchor is not null));
    }

    // Match DocumentInspector.RemoveBookmarks/RemoveComments scopes using the canonical walker.
    // A header/footer's differently authored traversal must not be approximated as a body table.
    private static IEnumerable<Paragraph> BodyParagraphs(TextDocument document) =>
        TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.Body,
            TextDocumentStoryTraversalOptions.IncludeShapeTextBoxes
            | TextDocumentStoryTraversalOptions.IncludeNestedTables
            | TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs);

    private static IEnumerable<Paragraph> AnchorParagraphs(TextDocument document) => BodyParagraphs(document).Concat(
        TextDocumentStoryTraversal.EnumerateParagraphs(document,
            TextDocumentStorySubset.HeadersFooters | TextDocumentStorySubset.Footnotes | TextDocumentStorySubset.Endnotes,
            TextDocumentStoryTraversalOptions.IncludeShapeTextBoxes
            | TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs));
}
