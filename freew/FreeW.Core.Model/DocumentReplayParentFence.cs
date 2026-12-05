namespace FreeW.Core.Model;

// A retained node must not acquire another canonical parent within the original document.
// This wider, read-only walk runs at replay preflight, never during ordinary recording.
// The model has no reverse owner registry; undiscoverable aliases in another document are not
// asserted absent by this check or by the existing source-bound command ownership contract.
internal static class DocumentReplayParentFence
{
    private readonly record struct Parent(object Owner, string Member, int Index);
    private sealed class ParentComparer : IEqualityComparer<Parent>
    {
        public bool Equals(Parent x, Parent y) => ReferenceEquals(x.Owner, y.Owner) && x.Member == y.Member && x.Index == y.Index;
        public int GetHashCode(Parent x) => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(x.Owner), x.Member, x.Index);
    }
    internal static void Validate(TextDocument document, DocumentOwnershipView boundary)
    {
        var relevant = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var pair in boundary.Entries)
        {
            Include(pair.Key.Owner);
            foreach (var value in pair.Value.Values) if (value is not null) Include(value);
        }
        if (relevant.Count == 0) return;
        var expected = new Dictionary<object, HashSet<Parent>>(ReferenceEqualityComparer.Instance);
        var actual = new Dictionary<object, HashSet<Parent>>(ReferenceEqualityComparer.Instance);
        foreach (var pair in boundary.Entries)
        {
            if (!pair.Value.CheckCurrent) continue; // note projection is a cache, not another owner
            var owner = pair.Key.Owner; var member = pair.Key.Member;
            if (owner is TextDocument && member.StartsWith("block:", StringComparison.Ordinal)
                && int.TryParse(member.AsSpan(6), out var position))
            {
                if (pair.Value.Values[0] is { } pointChild) ParentOf(expected, pointChild, owner, "blocks", position);
            }
            else if ((owner is TextDocument && member == "blocks") || (owner is Table && member == "rows")
                || (owner is TableRow && member == "cells") || (owner is TableCell && (member is "paragraphs" or "tables"))
                || ((owner is Footnote or Endnote) && member == "roots")
                || (owner is HeaderFooter && (member is "blocks" or "table" or "paragraphs"))
                || (owner is Shape && member == "text"))
                for (var index = 0; index < pair.Value.Values.Length; index++)
                    if (pair.Value.Values[index] is { } memberChild) ParentOf(expected, memberChild, owner, member, index);
        }
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Collection(document, "blocks", document.Blocks);
        foreach (var note in document.Footnotes.Values) Collection(note, "roots", note.OrderedBlocks ?? note.Content.Cast<Block>().ToArray());
        foreach (var note in document.Endnotes.Values) Collection(note, "roots", note.OrderedBlocks ?? note.Content.Cast<Block>().ToArray());
        foreach (var comment in document.Comments.Values) ScanComment(comment);
        var stories = new HashSet<HeaderFooter>(ReferenceEqualityComparer.Instance);
        foreach (var section in document.Sections) Store(section.HeadersFooters);
        Store(document.FinalSectionHeadersFooters);
        // Scan retained subgraphs too, but do not invent a parent edge for their artificial root.
        foreach (var node in relevant) Node(node);
        foreach (var owner in boundary.Entries.Keys.Select(edge => edge.Owner)
            .Distinct(ReferenceEqualityComparer.Instance))
            if (owner is HeaderFooter or Shape or Footnote or Endnote) Node(owner);
        foreach (var node in relevant)
        {
            var wanted = expected.GetValueOrDefault(node) ?? new(new ParentComparer());
            var found = actual.GetValueOrDefault(node) ?? new(new ParentComparer());
            if (wanted.Count > 1 || !wanted.SetEquals(found)) throw DocumentOwnershipView.Stale();
        }

        void Include(object node) { if (node is Block or TableRow or TableCell) relevant.Add(node); }
        void ParentOf(Dictionary<object, HashSet<Parent>> map, object child, object owner, string member, int index)
        {
            if (!relevant.Contains(child)) return;
            if (!map.TryGetValue(child, out var parents)) map.Add(child, parents = new(new ParentComparer()));
            parents.Add(new(owner, member, index));
        }
        void Collection<T>(object owner, string member, IEnumerable<T> children) where T : class
        {
            var index = 0;
            foreach (var child in children) { ParentOf(actual, child, owner, member, index++); Node(child); }
        }
        void Node(object node)
        {
            if (!seen.Add(node)) return;
            switch (node)
            {
                case Table table: Collection(table, "rows", table.Rows); break;
                case TableRow row: Collection(row, "cells", row.Cells); break;
                case TableCell cell:
                    Collection(cell, "paragraphs", cell.Paragraphs); Collection(cell, "tables", cell.NestedTables); break;
                case Paragraph paragraph:
                    foreach (var run in paragraph.Runs)
                    {
                        if (run.Shape is { } hostShape) Node(hostShape);
                        if (run.DrawingGroup is { } hostGroup) Node(hostGroup);
                    }
                    break;
                case Shape shape: Collection(shape, "text", shape.TextParagraphs); break;
                case HeaderFooter story: ScanStory(story); break;
                case Footnote note: Collection(note, "roots", note.OrderedBlocks ?? note.Content.Cast<Block>().ToArray()); break;
                case Endnote note: Collection(note, "roots", note.OrderedBlocks ?? note.Content.Cast<Block>().ToArray()); break;
                case DrawingGroup group:
                    foreach (var child in group.Children) if (child is Shape or DrawingGroup) Node(child);
                    break;
            }
        }
        void ScanComment(Comment comment)
        {
            if (!seen.Add(comment)) return;
            Collection(comment, "content", comment.Content);
            foreach (var reply in comment.Replies) ScanComment(reply);
        }
        void Store(SectionHeadersFooters store)
        {
            foreach (var story in new[] { store.Header, store.Footer, store.FirstHeader, store.FirstFooter, store.EvenHeader, store.EvenFooter })
            {
                if (story is null || !stories.Add(story)) continue;
                ScanStory(story);
            }
        }
        void ScanStory(HeaderFooter story)
        {
            if (story.HasOrderedBlocks) Collection(story, "blocks", story.OrderedBlocks!);
            else if (story.Table is { } table) Collection(story, "table", new[] { table });
            else Collection(story, "paragraphs", story.Paragraphs);
        }
    }
}
