using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

public readonly record struct DocumentNoteAnchor(int Id, DocumentNoteMarkerPosition? Position, Run Run, Paragraph Paragraph,
    int ParagraphOffset);

public static class DocumentNoteAnchorPlanner
{
    /// <summary>Projects body and table references. Nested tables have no direct-cell position.</summary>
    public static IEnumerable<DocumentNoteAnchor> ReferencesInBlock(Block block, int blockIndex, bool footnote)
    {
        static IEnumerable<DocumentNoteAnchor> InParagraph(
            Paragraph paragraph, Func<int, DocumentNoteMarkerPosition>? positionAt, bool footnote)
        {
            var offset = 0;
            foreach (var run in paragraph.Runs)
            {
                var id = footnote ? run.FootnoteId : run.EndnoteId;
                if (id is { } value)
                    yield return new DocumentNoteAnchor(value, positionAt?.Invoke(offset), run, paragraph, offset);
                offset += run.Text.Length;
            }
        }

        static IEnumerable<DocumentNoteAnchor> InNestedTable(Table table, bool footnote)
        {
            foreach (var row in table.Rows)
                foreach (var cell in row.Cells)
                {
                    foreach (var child in TextDocumentStoryTraversal.EnumerateCellBlocks(cell))
                        if (child is Paragraph paragraph)
                        {
                            foreach (var anchor in InParagraph(paragraph, null, footnote))
                                yield return anchor;
                        }
                        else if (child is Table nested)
                            foreach (var anchor in InNestedTable(nested, footnote))
                                yield return anchor;
                }
        }

        if (block is Paragraph paragraph)
        {
            foreach (var anchor in InParagraph(paragraph, offset => DocumentNoteMarkerPosition.Body(blockIndex, offset), footnote))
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
                                         offset => DocumentNoteMarkerPosition.TableCell(blockIndex, row, cell.StartColumn, paragraphIndex, offset), footnote))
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
