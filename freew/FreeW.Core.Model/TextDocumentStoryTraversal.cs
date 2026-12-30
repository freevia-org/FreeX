namespace FreeW.Core.Model;

[Flags]
public enum TextDocumentStoryTraversalOptions
{
    None = 0,
    IncludeTextBoxes = 1,
    PreserveDuplicateParagraphs = 2,
    IncludeShapeTextBoxes = 4,
    IncludeNestedTables = 8,
}

[Flags]
public enum TextDocumentStorySubset
{
    None = 0,
    Body = 1,
    HeadersFooters = 2,
    Footnotes = 4,
    Endnotes = 8,
    All = Body | HeadersFooters | Footnotes | Endnotes,
}

/// <summary>
/// Owns the canonical paragraph walks shared by package, document-model, and presentation services.
/// Story subsets and structural expansion remain caller-selected so body-only consumers do not silently
/// acquire headers, notes, nested tables, or text boxes. Comment ordering is supplied by the caller because
/// package serialization and model services intentionally use different thread-order policies.
/// </summary>
public static class TextDocumentStoryTraversal
{
    /// <summary>Enumerates a cell's paragraphs and nested tables in their authored order.</summary>
    public static IEnumerable<Block> EnumerateCellBlocks(TableCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        if (cell.NestedTables.Count == 0)
        {
            foreach (var paragraph in cell.Paragraphs)
                yield return paragraph;
            yield break;
        }
        var tablesByOffset = Enumerable.Range(0, cell.NestedTables.Count).ToLookup(table =>
            table < cell.NestedTableParagraphOffsets.Count
                ? Math.Clamp(cell.NestedTableParagraphOffsets[table], 0, cell.Paragraphs.Count) : 0);
        for (var paragraph = 0; paragraph <= cell.Paragraphs.Count; paragraph++)
        {
            foreach (var table in tablesByOffset[paragraph])
                yield return cell.NestedTables[table];
            if (paragraph < cell.Paragraphs.Count)
                yield return cell.Paragraphs[paragraph];
        }
    }

    public static IEnumerable<Paragraph> EnumerateBlockParagraphs(
        IEnumerable<Block> blocks,
        TextDocumentStoryTraversalOptions options = TextDocumentStoryTraversalOptions.None)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        foreach (var block in blocks)
            foreach (var paragraph in EnumerateBlockParagraphsCore(block, options))
                yield return paragraph;
    }

    public static IEnumerable<Paragraph> EnumerateParagraphs(
        TextDocument document,
        IEnumerable<Paragraph> commentParagraphs,
        TextDocumentStoryTraversalOptions options = TextDocumentStoryTraversalOptions.None)
        => EnumerateParagraphs(
            document,
            TextDocumentStorySubset.All,
            commentParagraphs,
            options);

    public static IEnumerable<Paragraph> EnumerateParagraphs(
        TextDocument document,
        TextDocumentStorySubset stories,
        TextDocumentStoryTraversalOptions options = TextDocumentStoryTraversalOptions.None)
        => EnumerateParagraphs(document, stories, [], options);

    private static IEnumerable<Paragraph> EnumerateParagraphs(
        TextDocument document,
        TextDocumentStorySubset stories,
        IEnumerable<Paragraph> commentParagraphs,
        TextDocumentStoryTraversalOptions options)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(commentParagraphs);

        var preserveDuplicates = options.HasFlag(TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs);
        var seen = preserveDuplicates ? null : new HashSet<Paragraph>(ReferenceEqualityComparer.Instance);

        foreach (var paragraph in EnumerateRawParagraphs(document, stories, commentParagraphs, options))
            if (seen is null || seen.Add(paragraph))
                yield return paragraph;
    }

    private static IEnumerable<Paragraph> EnumerateRawParagraphs(
        TextDocument document,
        TextDocumentStorySubset stories,
        IEnumerable<Paragraph> commentParagraphs,
        TextDocumentStoryTraversalOptions options)
    {
        if (stories.HasFlag(TextDocumentStorySubset.Body))
        {
            foreach (var block in document.Blocks)
                foreach (var paragraph in EnumerateBlockParagraphsCore(block, options))
                    foreach (var item in ExpandParagraph(paragraph, options))
                        yield return item;
        }

        if (stories.HasFlag(TextDocumentStorySubset.HeadersFooters))
        {
            foreach (var section in document.Sections)
            {
                foreach (var content in EnumerateHeadersFooters(section.HeadersFooters))
                {
                    // The flat header view aliases direct cell paragraphs but omits nested tables.
                    var paragraphs = content.Table is { } table &&
                                     options.HasFlag(TextDocumentStoryTraversalOptions.IncludeNestedTables)
                        ? EnumerateBlockParagraphs([table], options)
                        : content.Paragraphs;
                    foreach (var paragraph in paragraphs)
                        foreach (var item in ExpandParagraph(paragraph, options))
                            yield return item;
                }
            }
        }

        if (stories.HasFlag(TextDocumentStorySubset.Footnotes))
        {
            foreach (var paragraph in document.Footnotes.Values.SelectMany(note => note.Content))
                foreach (var item in ExpandParagraph(paragraph, options))
                    yield return item;
        }

        if (stories.HasFlag(TextDocumentStorySubset.Endnotes))
        {
            foreach (var paragraph in document.Endnotes.Values.SelectMany(note => note.Content))
                foreach (var item in ExpandParagraph(paragraph, options))
                    yield return item;
        }

        foreach (var paragraph in commentParagraphs)
            foreach (var item in ExpandParagraph(paragraph, options))
                yield return item;
    }

    private static IEnumerable<HeaderFooter> EnumerateHeadersFooters(SectionHeadersFooters headersFooters)
    {
        if (headersFooters.Header is { } header)
            yield return header;
        if (headersFooters.Footer is { } footer)
            yield return footer;
        if (headersFooters.EvenHeader is { } evenHeader)
            yield return evenHeader;
        if (headersFooters.EvenFooter is { } evenFooter)
            yield return evenFooter;
        if (headersFooters.FirstHeader is { } firstHeader)
            yield return firstHeader;
        if (headersFooters.FirstFooter is { } firstFooter)
            yield return firstFooter;
    }

    private static IEnumerable<Paragraph> EnumerateBlockParagraphsCore(
        Block block,
        TextDocumentStoryTraversalOptions options)
    {
        if (block is Paragraph paragraph)
        {
            yield return paragraph;
            yield break;
        }

        if (block is not Table table)
            yield break;

        foreach (var row in table.Rows)
            foreach (var cell in row.Cells)
            {
                foreach (var child in EnumerateCellBlocks(cell))
                    if (child is Paragraph || options.HasFlag(TextDocumentStoryTraversalOptions.IncludeNestedTables))
                        foreach (var childParagraph in EnumerateBlockParagraphsCore(child, options))
                            yield return childParagraph;
            }
    }

    private static IEnumerable<Paragraph> ExpandParagraph(
        Paragraph paragraph,
        TextDocumentStoryTraversalOptions options)
    {
        yield return paragraph;
        foreach (var run in paragraph.Runs)
        {
            if ((options.HasFlag(TextDocumentStoryTraversalOptions.IncludeTextBoxes)
                    || options.HasFlag(TextDocumentStoryTraversalOptions.IncludeShapeTextBoxes))
                && run.Shape is { } shape)
            {
                foreach (var nested in shape.TextParagraphs.SelectMany(item => ExpandParagraph(item, options)))
                    yield return nested;
            }

            if (options.HasFlag(TextDocumentStoryTraversalOptions.IncludeTextBoxes)
                && run.DrawingGroup is { } group)
            {
                foreach (var shapeChild in group.Children.OfType<Shape>())
                    foreach (var nested in shapeChild.TextParagraphs.SelectMany(item => ExpandParagraph(item, options)))
                        yield return nested;
            }
        }
    }
}
