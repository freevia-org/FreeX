namespace FreeW.Core.Model;

// Publication-time ownership check. Uses the proposed cell/row arrays, not the current graph,
// and never treats the compatibility aliases as additional canonical parents.
internal static class NoteGraphOwnership
{
    internal static void Validate(NoteStoryOwner owner, HeaderFooterStoryStructure proposed)
    {
        var nodes = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var wrappers = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        Walk(proposed.Roots, owner.Note, proposed, true);
        Walk(owner.Document.Blocks, owner.Document, null, false);
        foreach (var note in owner.Document.Footnotes.Values)
            if (!ReferenceEquals(note, owner.Note)) { note.EnsureValidStructure(); Walk(note.OrderedBlocks ?? note.Content.Cast<Block>().ToArray(), note, null, false); }
        foreach (var note in owner.Document.Endnotes.Values)
            if (!ReferenceEquals(note, owner.Note)) { note.EnsureValidStructure(); Walk(note.OrderedBlocks ?? note.Content.Cast<Block>().ToArray(), note, null, false); }
        var stories = new HashSet<HeaderFooter>(ReferenceEqualityComparer.Instance);
        foreach (var section in owner.Document.Sections) Store(section.HeadersFooters);
        Store(owner.Document.FinalSectionHeadersFooters);
        var comments = new HashSet<Comment>(ReferenceEqualityComparer.Instance);
        foreach (var comment in owner.Document.Comments.Values) CommentTree(comment);

        void Store(SectionHeadersFooters store)
        {
            foreach (var story in new[] { store.Header, store.Footer, store.FirstHeader, store.FirstFooter, store.EvenHeader, store.EvenFooter })
            {
                if (story is null || !stories.Add(story)) continue;
                story.EnsureValidStructure();
                Walk(story.OrderedBlocks ?? (story.Table is { } table ? new Block[] { table } : story.Paragraphs.Cast<Block>().ToArray()), story, null, false);
            }
        }
        void CommentTree(Comment comment)
        {
            if (!comments.Add(comment)) return;
            Walk(comment.Content, comment, null, false);
            foreach (var reply in comment.Replies) CommentTree(reply);
        }
        void Walk(IEnumerable<Block> roots, object container, HeaderFooterStoryStructure? snapshot, bool candidate)
        {
            var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var block in roots) BlockNode(block, container);
            void Own(object node)
            {
                if (candidate ? !nodes.Add(node) : nodes.Contains(node))
                    throw owner.Error("A proposed note node has a duplicate or foreign canonical parent.");
            }
            void Wrapper(object? wrapper, object parent)
            {
                if (wrapper is null) return;
                if (candidate)
                {
                    if (wrappers.TryGetValue(wrapper, out var previous) && !ReferenceEquals(previous, parent))
                        throw owner.Error("A note wrapper spans different containers.");
                    wrappers[wrapper] = parent;
                }
                else
                {
                    // Foreign body/text-box stories permit nested block wrappers. The candidate
                    // note's direct envelope may be an ancestor rather than that block's leaf.
                    // Inspect the complete identity chain without rejecting unrelated nesting.
                    if (wrapper is BlockContentControl control)
                    {
                        var chain = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
                        for (BlockContentControl? current = control; current is not null && chain.Add(current); current = current.Parent)
                            if (wrappers.ContainsKey(current)) throw owner.Error("A note wrapper is shared with another owner.");
                    }
                    else if (wrappers.ContainsKey(wrapper)) throw owner.Error("A note wrapper is shared with another owner.");
                }
            }
            void BlockNode(Block block, object parent)
            {
                Own(block);
                if (!visited.Add(block)) { if (candidate) throw owner.Error("The proposed note graph is cyclic."); return; }
                Wrapper(block.BlockContentControl, parent); Wrapper(block.BlockCustomXml, parent);
                if (block is Paragraph paragraph)
                {
                    foreach (var run in paragraph.Runs)
                    {
                        if (run.Shape is { } shape) ShapeNode(shape);
                        if (run.DrawingGroup is { } group) GroupNode(group);
                    }
                }
                else if (block is Table table)
                    foreach (var row in snapshot is not null ? snapshot.Rows[table] : table.Rows.ToArray())
                    {
                        Own(row); Wrapper(row.RowContentControl, table);
                        foreach (var cell in snapshot is not null ? snapshot.RowCells[row] : row.Cells.ToArray())
                        {
                            Own(cell); Wrapper(cell.CellContentControl, row);
                            if (snapshot is not null)
                                foreach (var child in snapshot.Cells[cell].Blocks()) BlockNode(child, cell);
                            else
                            {
                                foreach (var p in cell.Paragraphs) BlockNode(p, cell);
                                foreach (var nested in cell.NestedTables) BlockNode(nested, cell);
                            }
                        }
                    }
            }
            void ShapeNode(Shape shape)
            {
                Own(shape); if (!visited.Add(shape)) return;
                foreach (var paragraph in shape.TextParagraphs) BlockNode(paragraph, shape);
            }
            void GroupNode(DrawingGroup group)
            {
                Own(group); if (!visited.Add(group)) return;
                foreach (var child in group.Children)
                    if (child is Shape shape) ShapeNode(shape); else if (child is DrawingGroup nested) GroupNode(nested);
            }
        }
    }
}
