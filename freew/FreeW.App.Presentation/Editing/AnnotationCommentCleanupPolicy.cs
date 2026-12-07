using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

// Shared policy only. The existing source wrapper and a post-plan resource delta retain their
// separate command/history responsibilities; neither approximates the other's cleanup rules.
internal static class AnnotationCommentCleanupPolicy
{
    internal sealed record ReferenceRemoval(Paragraph Paragraph, Run[] BeforeRuns,
        BookmarkBoundary[] BeforeBookmarks, Run[] AfterRuns, BookmarkBoundary[] AfterBookmarks);

    internal static IEnumerable<Paragraph> Paragraphs(TextDocument document, bool preserveDuplicates = false) =>
        TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.All,
            TextDocumentStoryTraversalOptions.IncludeTextBoxes | TextDocumentStoryTraversalOptions.IncludeShapeTextBoxes
            | TextDocumentStoryTraversalOptions.IncludeNestedTables
            | (preserveDuplicates ? TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs : TextDocumentStoryTraversalOptions.None));

    internal static bool IsRealAnchor(Run run) => !run.IsCommentReference
        && (run.Text.Length > 0 || RevisionEditPlanner.RunCarriesNonTextContent(run));

    // Comment content is not a live range under the cleanup policy. It is nevertheless another
    // physical owner when checking whether a certified (possibly detached) note node was aliased.
    internal static IEnumerable<Paragraph> OwnershipParagraphsIncludingComments(TextDocument document)
    {
        var comments = new List<Paragraph>(); var work = new Stack<Comment>(document.Comments.Values);
        var seen = new HashSet<Comment>(ReferenceEqualityComparer.Instance);
        while (work.TryPop(out var comment))
        {
            if (!seen.Add(comment)) continue;
            comments.AddRange(comment.Content); foreach (var reply in comment.Replies) work.Push(reply);
        }
        return TextDocumentStoryTraversal.EnumerateParagraphs(document, comments,
            TextDocumentStoryTraversalOptions.IncludeTextBoxes | TextDocumentStoryTraversalOptions.IncludeShapeTextBoxes
            | TextDocumentStoryTraversalOptions.IncludeNestedTables | TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs);
    }

    internal static HashSet<int> RealRoots(IEnumerable<Paragraph> paragraphs, IReadOnlyDictionary<int, Comment> roots) =>
        paragraphs.SelectMany(paragraph => paragraph.Runs).Where(IsRealAnchor)
            .Select(run => run.CommentId).OfType<int>().Where(roots.ContainsKey).Select(id => roots[id].Id).ToHashSet();

    internal static ReferenceRemoval? PlanReferenceRemoval(Paragraph paragraph,
        IReadOnlyDictionary<int, Comment> roots, HashSet<int> lostRoots)
    {
        bool IsLost(Run run) => run.IsCommentReference && run.CommentId is { } id
            && roots.TryGetValue(id, out var root) && lostRoots.Contains(root.Id);
        if (!paragraph.Runs.Any(IsLost)) return null;
        var before = paragraph.Runs.ToArray(); var bookmarks = paragraph.BookmarkBoundaries.ToArray();
        var kept = new List<Run>(); var boundaries = new int[before.Length + 1];
        for (var index = 0; index < before.Length; index++)
        { boundaries[index] = kept.Count; if (!IsLost(before[index])) kept.Add(before[index]); }
        boundaries[^1] = kept.Count;
        var afterBookmarks = bookmarks.Select(boundary => boundary with
        { RunIndex = boundaries[Math.Clamp(boundary.RunIndex, 0, before.Length)] }).ToArray();
        return new(paragraph, before, bookmarks, kept.ToArray(), afterBookmarks);
    }

    internal static void Publish(ReferenceRemoval plan, bool after)
    {
        var runs = after ? plan.AfterRuns : plan.BeforeRuns;
        var bookmarks = after ? plan.AfterBookmarks : plan.BeforeBookmarks;
        plan.Paragraph.Runs.Clear(); plan.Paragraph.Runs.AddRange(runs);
        plan.Paragraph.BookmarkBoundaries.Clear(); plan.Paragraph.BookmarkBoundaries.AddRange(bookmarks);
    }
}
