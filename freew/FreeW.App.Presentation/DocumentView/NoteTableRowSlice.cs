using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>A contiguous group of note-table rows, retaining the original cell ownership.</summary>
public sealed record NoteTableRowSlice(Table Source, int FirstRow, int RowCount)
{
    public int SourceEnd { get; init; }
    public IReadOnlyList<NoteTableCellRange>? CellRanges { get; init; }
    public IReadOnlyDictionary<Paragraph, NoteTableCellRange>? ParagraphRanges { get; init; }
    public bool IsPartial { get; init; }

    public Table CreateTable(Func<NoteTableCellRange, IReadOnlyList<Paragraph>>? project = null)
    {
        var table = new Table
        {
            Formatting = Source.Formatting,
            TableStyleId = Source.TableStyleId,
            Borders = Source.Borders,
            PreferredWidthPt = Source.PreferredWidthPt,
            PreferredWidthPercent = Source.PreferredWidthPercent,
            Alignment = Source.Alignment,
            IndentFromLeftPt = Source.IndentFromLeftPt,
            RightToLeft = Source.RightToLeft,
            AutoFit = Source.AutoFit
        };
        table.ColumnWidthsPt.AddRange(Source.ColumnWidthsPt);
        if (!IsPartial || CellRanges is null || project is null)
            table.Rows.AddRange(Source.Rows.Skip(FirstRow).Take(RowCount));
        else
        {
            var rangeIndex = 0;
            foreach (var sourceRow in Source.Rows.Skip(FirstRow).Take(RowCount))
            {
                var row = new TableRow { GridBefore = sourceRow.GridBefore, GridAfter = sourceRow.GridAfter };
                foreach (var source in sourceRow.Cells)
                {
                    var cell = CopyCell(source);
                    var range = CellRanges[rangeIndex++];
                    if (ParagraphRanges is not null)
                        ProjectCell(source, cell, range, ParagraphRanges, project);
                    else
                        cell.Paragraphs.AddRange(project(range));
                    if (cell.Paragraphs.Count == 0) cell.Paragraphs.Add(new Paragraph());
                    row.Cells.Add(cell);
                }
                table.Rows.Add(row);
            }
        }
        return table;
    }

    private static TableCell CopyCell(TableCell source) => new()
    {
        ShadingColorHex = source.ShadingColorHex, WidthPt = source.WidthPt, GridSpan = source.GridSpan,
        VerticalMerge = source.VerticalMerge, VerticalAlignment = source.VerticalAlignment,
        Margins = source.Margins, Borders = source.Borders, TextDirection = source.TextDirection,
        WrapText = source.WrapText, FitText = source.FitText
    };

    private static void ProjectCell(TableCell source, TableCell target, NoteTableCellRange range,
        IReadOnlyDictionary<Paragraph, NoteTableCellRange> paragraphs,
        Func<NoteTableCellRange, IReadOnlyList<Paragraph>> project)
    {
        foreach (var block in TextDocumentStoryTraversal.EnumerateCellBlocks(source))
        {
            if (block is Paragraph paragraph && paragraphs.TryGetValue(paragraph, out var sourceRange)
                && Intersect(sourceRange, range) is { } part)
                target.Paragraphs.AddRange(project(part));
            else if (block is Table nested && ProjectNestedTable(nested, range, paragraphs, project) is { } table)
            {
                target.NestedTableParagraphOffsets.Add(target.Paragraphs.Count);
                target.NestedTables.Add(table);
            }
        }
    }

    private static Table? ProjectNestedTable(Table source, NoteTableCellRange range,
        IReadOnlyDictionary<Paragraph, NoteTableCellRange> paragraphs,
        Func<NoteTableCellRange, IReadOnlyList<Paragraph>> project)
    {
        var active = source.Rows.Select((row, index) => (row, index)).Where(item => item.row.Cells.Any(cell =>
            TextDocumentStoryTraversal.EnumerateBlockParagraphs(TextDocumentStoryTraversal.EnumerateCellBlocks(cell),
                TextDocumentStoryTraversalOptions.IncludeNestedTables).Any(p => paragraphs.TryGetValue(p, out var r) && Intersect(r, range) is not null)))
            .Select(item => item.index).ToArray();
        if (active.Length == 0) return null;
        var table = new NoteTableRowSlice(source, 0, 0).CreateTable();
        for (var index = active[0]; index <= active[^1]; index++)
        {
            var sourceRow = source.Rows[index];
            var row = new TableRow { GridBefore = sourceRow.GridBefore, GridAfter = sourceRow.GridAfter };
            foreach (var sourceCell in sourceRow.Cells)
            {
                var cell = CopyCell(sourceCell);
                if (index == active[0] && cell.VerticalMerge == VerticalMergeState.Continue)
                    cell.VerticalMerge = VerticalMergeState.Restart;
                ProjectCell(sourceCell, cell, range, paragraphs, project);
                if (cell.Paragraphs.Count == 0) cell.Paragraphs.Add(new Paragraph());
                row.Cells.Add(cell);
            }
            table.Rows.Add(row);
        }
        return table;
    }

    private static NoteTableCellRange? Intersect(NoteTableCellRange source, NoteTableCellRange range)
    {
        var start = Math.Max(source.Start, range.Start);
        var end = Math.Min(source.End, range.End);
        if (end < start || end == start && !(source.Start == source.End && start >= range.Start && start < range.End))
            return null;
        return new(start, end) { Text = source.Text[(start - source.Start)..(end - source.Start)] };
    }
}

public readonly record struct NoteTableCellRange(int Start, int End)
{
    public string Text { get; init; } = string.Empty;
}
