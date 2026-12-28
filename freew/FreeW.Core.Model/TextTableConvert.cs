namespace FreeW.Core.Model;

/// <summary>
/// Pure, deterministic converters between a run of paragraphs and a <see cref="Table"/>, splitting
/// (or joining) on a single delimiter character. Text-to-table splits each paragraph's plain text on
/// the delimiter into cells, padding short rows so every row has the same column count. Table-to-text
/// joins each row's cell text with the delimiter, one paragraph per row. Both build fresh model
/// objects from the source text only (formatting is intentionally not carried), so the result is fully
/// determined by the input.
/// </summary>
public static class TextTableConvert
{
    /// <summary>
    /// Build a <see cref="Table"/> from <paramref name="paragraphs"/>: each paragraph becomes one row,
    /// its <see cref="Paragraph.PlainText"/> split on <paramref name="delimiter"/> into cells. The
    /// column count is the widest row's; shorter rows are padded with empty cells so the table is
    /// rectangular. An empty input yields a table with a single empty cell so the result is always a
    /// usable table.
    /// </summary>
    public static Table TextToTable(IReadOnlyList<Paragraph> paragraphs, char delimiter)
    {
        ArgumentNullException.ThrowIfNull(paragraphs);

        // Split every paragraph first so we can size the grid to the widest row before building cells.
        var split = paragraphs.Select(p => SplitRanges(p, delimiter)).ToList();
        var columns = split.Count == 0 ? 1 : Math.Max(1, split.Max(parts => parts.Count));

        var table = new Table();
        if (split.Count == 0)
        {
            // No source paragraphs: emit a single empty cell so callers always get a valid table.
            var only = new TableRow();
            only.Cells.Add(new TableCell(string.Empty));
            table.Rows.Add(only);
            return table;
        }

        for (var rowIndex = 0; rowIndex < split.Count; rowIndex++)
        {
            var parts = split[rowIndex];
            var source = paragraphs[rowIndex];
            var boundaries = BookmarkBoundaryMapper.Capture(source);
            var row = new TableRow();
            var offset = 0;
            for (var c = 0; c < columns; c++)
            {
                var cell = new TableCell(string.Empty);
                if (c < parts.Count)
                {
                    var end = parts[c].End;
                    offset = parts[c].Start;
                    var fragment = DocumentModelCloner.CloneParagraphTextRange(source, offset, end, RevisionClonePolicy.Preserve);
                    // Section properties belong to the body boundary, never to a table cell.
                    fragment.SectionBreak = null;
                    if (end < source.PlainText.Length)
                    {
                        var runOffset = 0;
                        foreach (var run in source.Runs)
                        {
                            if (runOffset == end && run.Text.Length == 0)
                                fragment.Runs.Add(DocumentModelCloner.CloneRun(run, RevisionClonePolicy.Preserve));
                            runOffset += run.Text.Length;
                        }
                    }
                    fragment.BookmarkBoundaries.Clear();
                    fragment.PermissionBoundaries.Clear();
                    if (c > 0) fragment.BookmarkNames.Clear();
                    BookmarkBoundaryMapper.Restore(fragment, boundaries
                        .Where(b => b.TextOffset >= offset && b.TextOffset <= end).ToArray(), position => position - offset);
                    cell.Paragraphs.Clear();
                    cell.Paragraphs.Add(fragment);
                }
                row.Cells.Add(cell);
            }
            table.Rows.Add(row);
        }
        return table;
    }

    private static IReadOnlyList<(int Start, int End)> SplitRanges(Paragraph paragraph, char delimiter)
    {
        var ranges = new List<(int, int)>();
        var start = 0;
        var offset = 0;
        foreach (var run in paragraph.Runs)
        {
            // A field or drawing is one object even when its displayed text contains the delimiter.
            var atomic = run.FieldKind != RunFieldKind.None || run.ComplexField is not null || run.TableFormula is not null
                || run.Image is not null || run.Equation is not null || run.Shape is not null || run.WordArt is not null
                || run.Ruby is not null || run.Chart is not null || run.EmbeddedObject is not null || run.SmartArt is not null
                || run.PreservedDrawing is not null || run.DrawingGroup is not null || run.SubDocument is not null
                || run.PositionalTab is not null || run.FootnoteId is not null || run.EndnoteId is not null
                || run.IsCommentReference || run.CrossReference is not null || run.Citation is not null;
            if (!atomic)
            {
                for (var i = 0; i < run.Text.Length; i++)
                {
                    if (run.Text[i] != delimiter) continue;
                    ranges.Add((start, offset + i));
                    start = offset + i + 1;
                }
            }
            offset += run.Text.Length;
        }
        ranges.Add((start, offset));
        return ranges;
    }

    /// <summary>
    /// Flatten <paramref name="table"/> into paragraphs: one paragraph per row, the row's cell texts
    /// (<see cref="TableCell.PlainText"/>) joined by <paramref name="delimiter"/>. A cell spanning
    /// multiple paragraphs or nested tables contributes their newline-joined content in reading order.
    /// The output is a fresh list of new <see cref="Paragraph"/> instances.
    /// </summary>
    public static IReadOnlyList<Paragraph> TableToText(Table table, char delimiter)
    {
        ArgumentNullException.ThrowIfNull(table);

        var result = new List<Paragraph>(table.Rows.Count);
        foreach (var row in table.Rows)
        {
            var cellParagraphs = row.Cells.Select(c => CellTextParagraphs(c, delimiter).ToList()).ToList();
            var first = cellParagraphs.SelectMany(p => p).FirstOrDefault();
            var line = first is null ? new Paragraph() : DocumentModelCloner.CloneParagraph(first, RevisionClonePolicy.Preserve);
            line.Runs.Clear();
            line.BookmarkBoundaries.Clear();
            line.PermissionBoundaries.Clear();
            line.BookmarkNames.Clear();
            var boundaries = new List<BookmarkBoundaryMapper.Position>();
            var offset = 0;
            for (var cellIndex = 0; cellIndex < row.Cells.Count; cellIndex++)
            {
                if (cellIndex > 0)
                {
                    line.Runs.Add(new Run(delimiter.ToString()));
                    offset++;
                }
                var paragraphs = cellParagraphs[cellIndex];
                for (var paragraphIndex = 0; paragraphIndex < paragraphs.Count; paragraphIndex++)
                {
                    if (paragraphIndex > 0)
                    {
                        line.Runs.Add(new Run("\n"));
                        offset++;
                    }
                    var paragraph = paragraphs[paragraphIndex];
                    boundaries.AddRange(BookmarkBoundaryMapper.Capture(paragraph)
                        .Select(b => b with { TextOffset = b.TextOffset + offset }));
                    foreach (var name in paragraph.BookmarkNames)
                        if (!line.BookmarkNames.Contains(name)) line.BookmarkNames.Add(name);
                    line.Runs.AddRange(DocumentModelCloner.CloneParagraph(paragraph, RevisionClonePolicy.Preserve).Runs);
                    offset += paragraph.PlainText.Length;
                }
            }
            if (line.Runs.Count == 0) line.Runs.Add(new Run(string.Empty));
            BookmarkBoundaryMapper.Restore(line, boundaries);
            result.Add(line);
        }
        return result;
    }

    private static IEnumerable<Paragraph> CellTextParagraphs(TableCell cell, char delimiter)
    {
        // Nested tables are interleaved with paragraphs by their paragraph offsets.
        for (var position = 0; position <= cell.Paragraphs.Count; position++)
        {
            for (var index = 0; index < cell.NestedTables.Count; index++)
            {
                var offset = index < cell.NestedTableParagraphOffsets.Count
                    ? Math.Clamp(cell.NestedTableParagraphOffsets[index], 0, cell.Paragraphs.Count) : 0;
                if (offset != position) continue;
                foreach (var paragraph in TableToText(cell.NestedTables[index], delimiter))
                    yield return paragraph;
            }
            if (position < cell.Paragraphs.Count)
                yield return cell.Paragraphs[position];
        }
    }
}
