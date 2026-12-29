using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

public readonly record struct DocumentNoteAnchor(int Id, DocumentNoteMarkerPosition? Position, Run Run, Paragraph Paragraph,
    int ParagraphOffset);

public static class DocumentNoteAnchorPlanner
{
    /// <summary>Projects body and table references. Nested tables have no direct-cell position.</summary>
    public static IEnumerable<DocumentNoteAnchor> ReferencesInBlock(Block block, int blockIndex, bool footnote)
    {
        var seenParagraphs = new HashSet<Paragraph>();
        var seenGroups = new HashSet<DrawingGroup>();

        static IEnumerable<DocumentNoteAnchor> InParagraph(
            Paragraph paragraph, Func<int, DocumentNoteMarkerPosition>? positionAt, bool footnote,
            HashSet<Paragraph> seenParagraphs, HashSet<DrawingGroup> seenGroups)
        {
            if (!seenParagraphs.Add(paragraph)) yield break;
            var offset = 0;
            foreach (var run in paragraph.Runs)
            {
                var id = footnote ? run.FootnoteId : run.EndnoteId;
                if (id is { } value)
                    yield return new DocumentNoteAnchor(value, positionAt?.Invoke(offset), run, paragraph, offset);
                offset += run.Text.Length;
                if (run.Shape is { } shape)
                    foreach (var nested in shape.TextParagraphs)
                        foreach (var anchor in InParagraph(nested, null, footnote, seenParagraphs, seenGroups))
                            yield return anchor;
                if (run.DrawingGroup is { } group)
                    foreach (var anchor in InGroup(group, footnote, seenParagraphs, seenGroups))
                        yield return anchor;
            }
        }

        static IEnumerable<DocumentNoteAnchor> InGroup(DrawingGroup group, bool footnote,
            HashSet<Paragraph> paragraphs, HashSet<DrawingGroup> groups)
        {
            if (!groups.Add(group)) yield break;
            foreach (var child in group.Children)
            {
                if (child is Shape shape)
                    foreach (var paragraph in shape.TextParagraphs)
                        foreach (var anchor in InParagraph(paragraph, null, footnote, paragraphs, groups))
                            yield return anchor;
                if (child is DrawingGroup nested)
                    foreach (var anchor in InGroup(nested, footnote, paragraphs, groups))
                        yield return anchor;
            }
        }

        IEnumerable<DocumentNoteAnchor> InNestedTable(Table table, bool footnote)
        {
            foreach (var row in table.Rows)
                foreach (var cell in row.Cells)
                {
                    foreach (var child in TextDocumentStoryTraversal.EnumerateCellBlocks(cell))
                        if (child is Paragraph paragraph)
                        {
                            foreach (var anchor in InParagraph(paragraph, null, footnote, seenParagraphs, seenGroups))
                                yield return anchor;
                        }
                        else if (child is Table nested)
                            foreach (var anchor in InNestedTable(nested, footnote))
                                yield return anchor;
                }
        }

        if (block is Paragraph paragraph)
        {
            foreach (var anchor in InParagraph(paragraph, offset => DocumentNoteMarkerPosition.Body(blockIndex, offset), footnote, seenParagraphs, seenGroups))
                yield return anchor;
        }
        else if (block is Table table)
        {
            for (var row = 0; row < table.Rows.Count; row++)
                foreach (var cell in TableGridProjection.ProjectRow(table.Rows[row]))
                {
                    var index = 0;
                    foreach (var child in TextDocumentStoryTraversal.EnumerateCellBlocks(cell.Cell))
                        if (child is Paragraph childParagraph)
                        {
                            var paragraphIndex = index++;
                            foreach (var anchor in InParagraph(childParagraph,
                                         offset => DocumentNoteMarkerPosition.TableCell(blockIndex, row, cell.StartColumn, paragraphIndex, offset), footnote, seenParagraphs, seenGroups))
                                yield return anchor;
                        }
                        else if (child is Table nested)
                            foreach (var anchor in InNestedTable(nested, footnote))
                                yield return anchor;
                }
        }
    }

    /// <summary>Never infer across a page boundary or from a single neighboring glyph.</summary>
    public static int? ResolvePage(int? anchorPage, int? precedingPage, int? followingPage) =>
        anchorPage ?? (precedingPage is { } before && before == followingPage ? before : null);
}
