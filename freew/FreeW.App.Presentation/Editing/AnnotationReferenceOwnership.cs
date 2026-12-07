using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

// Finds the exact physical parent once, then retains only its model-edge readers. It does not
// re-resolve a replacement parent during replay or capture the document's entire body collection.
internal sealed class AnnotationReferenceOwnership
{
    private readonly (DocumentOwnershipCapture.Edge Key, Func<object?[]> Read)[] _readers;
    private AnnotationReferenceOwnership(DocumentOwnershipCapture capture) => _readers = capture.Finish().Entries
        .Select(pair => (pair.Key, pair.Value.Read)).ToArray();
    internal int EstimatedBytes => (int)Math.Min(int.MaxValue, 128L + _readers.Length * 96L
        + PruneOrphanedDocumentResourcesCommand.EstimateRetainedResources([], [], [],
            _readers.Select(reader => reader.Key.Owner).Where(owner => owner is not TextDocument)));
    internal void Capture(DocumentOwnershipCapture capture)
    { foreach (var (key, read) in _readers) capture.Add(key.Owner, key.Member, read); }

    internal static AnnotationReferenceOwnership Prepare(TextDocument document, Paragraph target)
    {
        var matches = new List<Action<DocumentOwnershipCapture>[]>();
        for (var index = 0; index < document.Blocks.Count; index++)
        {
            var position = index;
            Block(document.Blocks[index], [capture => capture.BlockAt(document, position)], 0);
        }
        var seenStories = new HashSet<HeaderFooter>(ReferenceEqualityComparer.Instance);
        var sections = document.Sections;
        for (var index = 0; index < sections.Count; index++)
        {
            var position = index; var store = sections[index].HeadersFooters;
            foreach (var slot in Enum.GetValues<HeaderFooterSlotKind>())
            {
                var kind = slot; var story = HeaderFooterDialogPlanner.GetSlot(store, slot);
                if (story is null || !seenStories.Add(story)) continue;
                Action<DocumentOwnershipCapture>[] root = [capture =>
                {
                    capture.Add(document, "annotation-section-store:" + position,
                        () => [document.Sections.ElementAtOrDefault(position)?.HeadersFooters]);
                    capture.Add(store, "annotation-hf-slot:" + kind, () => [HeaderFooterDialogPlanner.GetSlot(store, kind)]);
                }];
                if (story.HasOrderedBlocks)
                {
                    var path = Append(root, capture => capture.Add(story, "blocks", () => story.OrderedBlocks!.Cast<object?>().ToArray()));
                    foreach (var block in story.OrderedBlocks!) Block(block, path, 0);
                }
                else if (story.Table is { } table)
                    Block(table, Append(root, capture => capture.Add(story, "table", () => story.Table is { } current ? [current] : [])), 0);
                else
                {
                    var path = Append(root, capture => capture.Add(story, "paragraphs", () => story.Paragraphs.Cast<object?>().ToArray()));
                    foreach (var paragraph in story.Paragraphs) Block(paragraph, path, 0);
                }
            }
        }
        foreach (var pair in document.Footnotes) Note(pair.Key, true);
        foreach (var pair in document.Endnotes) Note(pair.Key, false);
        if (matches.Count != 1) throw new InvalidOperationException("The annotation reference has a missing or ambiguous canonical parent.");
        var metadata = new DocumentOwnershipCapture();
        foreach (var capture in matches[0]) capture(metadata);
        return new(metadata);

        void Note(int id, bool footnote)
        {
            var owner = NoteStoryOwner.Capture(document, id, footnote);
            foreach (var block in owner.Roots) Block(block, [owner.CaptureReplayOwnership], 0);
        }
        void Block(Block block, Action<DocumentOwnershipCapture>[] path, int depth)
        {
            if (depth > 64) throw new InvalidOperationException("The annotation reference parent graph is too deep.");
            if (block is Paragraph sourceParagraph)
            {
                var current = Append(path, capture => capture.Block(sourceParagraph));
                if (ReferenceEquals(sourceParagraph, target)) matches.Add(current);
                foreach (var run in sourceParagraph.Runs)
                {
                    if (run.Shape is { } shape) Shape(shape, current, depth + 1);
                    if (run.DrawingGroup is { } group) Group(group, current, depth + 1);
                }
            }
            else if (block is Table table)
                foreach (var row in table.Rows)
                    foreach (var cell in row.Cells)
                    {
                        var current = Append(path, capture => capture.Cell(table, row, cell));
                        foreach (var paragraph in cell.Paragraphs) Block(paragraph, current, depth + 1);
                        foreach (var nested in cell.NestedTables) Block(nested, current, depth + 1);
                    }
        }
        void Shape(Shape shape, Action<DocumentOwnershipCapture>[] path, int depth)
        {
            var current = Append(path, capture => capture.Add(shape, "text", () => shape.TextParagraphs.Cast<object?>().ToArray()));
            foreach (var paragraph in shape.TextParagraphs) Block(paragraph, current, depth + 1);
        }
        void Group(DrawingGroup group, Action<DocumentOwnershipCapture>[] path, int depth)
        {
            if (depth > 64) throw new InvalidOperationException("The annotation reference drawing graph is too deep.");
            var current = Append(path, capture => capture.Add(group, "annotation-group-children", () => group.Children.ToArray()));
            foreach (var child in group.Children)
                if (child is Shape shape) Shape(shape, current, depth + 1);
                else if (child is DrawingGroup nested) Group(nested, current, depth + 1);
        }
    }
    private static Action<DocumentOwnershipCapture>[] Append(Action<DocumentOwnershipCapture>[] path,
        Action<DocumentOwnershipCapture> edge) => [.. path, edge];
}
