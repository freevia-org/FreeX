namespace FreeW.Core.Model;

// Resolution can detach a paragraph, row, section or entire story. Retain the actual owners
// observed before execution, and read their applied edges as well as the live graph afterward.
// These are ownership witnesses, not replacement graphs or another revision implementation.
internal sealed class RevisionReplayOwnership(TextDocument document, bool includeParagraphPropertiesOwners = false)
{
    private readonly HashSet<Block> _blocks = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Section> _sections = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SectionHeadersFooters> _stores = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<HeaderFooter> _stories = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Footnote> _footnotes = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Endnote> _endnotes = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<DrawingGroup> _groups = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Shape> _shapes = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Run> _runs = new(ReferenceEqualityComparer.Instance);
    private readonly record struct NoteOwner(int Id, object Note);

    internal void Capture(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        var visited = new HashSet<Block>(ReferenceEqualityComparer.Instance);
        var visitedGroups = new HashSet<DrawingGroup>(ReferenceEqualityComparer.Instance);
        if (!ReferenceEquals(context.Document, document)) throw DocumentOwnershipView.Stale();
        capture.Blocks(document);
        capture.Add(document, "revision-final-slots", () => [document.FinalSectionHeadersFooters]);
        capture.Add(document, "revision-footnotes", () => document.Footnotes.OrderBy(pair => pair.Key)
            .Select(pair => (object?)new NoteOwner(pair.Key, pair.Value)).ToArray());
        capture.Add(document, "revision-endnotes", () => document.Endnotes.OrderBy(pair => pair.Key)
            .Select(pair => (object?)new NoteOwner(pair.Key, pair.Value)).ToArray());

        // Sections manufactures a convenience trailing Section on every read. Only authored
        // section-break objects and the stable final slot store are canonical owners.
        _sections.UnionWith(document.Blocks.OfType<Paragraph>()
            .Select(paragraph => paragraph.SectionBreak).OfType<Section>());
        _stores.Add(document.FinalSectionHeadersFooters);
        foreach (var section in _sections)
        {
            capture.Add(section, "revision-slots", () => [section.HeadersFooters]);
            _stores.Add(section.HeadersFooters);
        }
        foreach (var store in _stores)
        {
            capture.Add(store, "revision-stories", () => Slots(store).Cast<object?>().ToArray());
            foreach (var story in Slots(store)) if (story is not null) _stories.Add(story);
        }
        foreach (var story in _stories)
        {
            capture.Add(story, "revision-mode", () => [story.HasOrderedBlocks]);
            if (story.HasOrderedBlocks)
                Roots(story, "blocks", () => story.OrderedBlocks!);
            else if (story.Table is not null)
                Roots(story, "table", () => story.Table is { } table ? [table] : []);
            else Roots(story, "paragraphs", () => story.Paragraphs);
        }
        _footnotes.UnionWith(document.Footnotes.Values);
        _endnotes.UnionWith(document.Endnotes.Values);
        foreach (var note in _footnotes)
        {
            capture.Add(note, "revision-mode", () => [note.OrderedStory]);
            Roots(note, "roots", () => note.OrderedBlocks ?? note.Content.Cast<Block>().ToArray());
        }
        foreach (var note in _endnotes)
        {
            capture.Add(note, "revision-mode", () => [note.OrderedStory]);
            Roots(note, "roots", () => note.OrderedBlocks ?? note.Content.Cast<Block>().ToArray());
        }
        foreach (var block in document.Blocks) Observe(block);
        // A removed paragraph's shape text is retained just like a removed table's cells.
        // Revisit old blocks as well: later siblings can replace literal runs without changing
        // the canonical paragraph, while an attached shape still needs an exact owner fence.
        foreach (var block in _blocks.ToArray()) Observe(block);
        if (includeParagraphPropertiesOwners)
            foreach (var group in _groups.ToArray()) ObserveGroup(group);
        foreach (var shape in _shapes.ToArray())
            Roots(shape, "text", () => shape.TextParagraphs);
        foreach (var block in _blocks) capture.Block(block);
        foreach (var run in _runs)
        {
            capture.Add(run, "revision-shape", () => [run.Shape]);
            if (includeParagraphPropertiesOwners)
                capture.Add(run, "revision-drawing-group", () => [run.DrawingGroup]);
        }

        // Optional source-edge proof for pPr operations only. This does not resolve any grouped
        // run/mark revision, nor bypass the normal boundary or recorded stage validation.
        void ObserveGroup(DrawingGroup group)
        {
            if (!visitedGroups.Add(group)) return;
            _groups.Add(group);
            capture.Add(group, "revision-group-children", () => group.Children.ToArray());
            foreach (var child in group.Children)
                if (child is Shape shape)
                {
                    _shapes.Add(shape); Roots(shape, "text", () => shape.TextParagraphs);
                }
                else if (child is DrawingGroup nested) ObserveGroup(nested);
        }
        void Roots(object owner, string member, Func<IEnumerable<Block>> read)
        {
            capture.Add(owner, member, () => read().Cast<object?>().ToArray());
            foreach (var block in read()) Observe(block);
        }
        void Observe(Block block)
        {
            if (!visited.Add(block)) return;
            _blocks.Add(block);
            if (block is Paragraph paragraph)
            {
                foreach (var run in paragraph.Runs)
                {
                    _runs.Add(run);
                    if (run.Shape is { } shape && _shapes.Add(shape))
                        Roots(shape, "text", () => shape.TextParagraphs);
                    if (includeParagraphPropertiesOwners && run.DrawingGroup is { } group)
                        ObserveGroup(group);
                }
            }
            else if (block is Table table)
                foreach (var cell in table.Rows.SelectMany(row => row.Cells))
                {
                    foreach (var cellParagraph in cell.Paragraphs) Observe(cellParagraph);
                    foreach (var child in cell.NestedTables) Observe(child);
                }
        }
    }

    internal void ValidateStage(IDocumentCommandContext context, DocumentOwnershipView view)
    {
        if (!ReferenceEquals(context.Document, document)
            || !ReferenceEquals(view.Read<TextDocument>(context, "document")[0], document))
            throw DocumentOwnershipView.Stale();
        // The bus validates the entire group's boundary and parent fence before executing any
        // sibling. Per-step Before/After checks then validate the real intermediate graph.
    }

    private static HeaderFooter?[] Slots(SectionHeadersFooters store) =>
        [store.Header, store.Footer, store.FirstHeader, store.FirstFooter, store.EvenHeader, store.EvenFooter];
}
