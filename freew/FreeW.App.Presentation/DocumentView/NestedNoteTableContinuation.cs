using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>Advances nested cell stories in reading order, with parallel cells in each row group.</summary>
internal static class NestedNoteTableContinuation
{
    internal sealed record Part(IReadOnlyDictionary<Paragraph, NoteTableCellRange> Paragraphs,
        Dictionary<Paragraph, int> Positions, bool Complete);

    internal static Part Take(NoteTableRowSlice slice, IReadOnlyDictionary<Paragraph, int>? previous, int budget,
        Func<NoteTableCellRange, int, int, NoteTableCellRange> take)
    {
        var source = slice.ParagraphRanges!;
        var positions = new Dictionary<Paragraph, int>(ReferenceEqualityComparer.Instance);
        if (previous is not null)
            foreach (var (paragraph, position) in previous) positions.Add(paragraph, position);
        var parts = new Dictionary<Paragraph, NoteTableCellRange>(ReferenceEqualityComparer.Instance);

        (bool Complete, int Used) VisitParagraph(Paragraph paragraph, int available)
        {
            var range = source[paragraph];
            var start = positions.GetValueOrDefault(paragraph, range.Start);
            if (start > range.End) return (true, 0);
            if (available <= 0) return (false, 0);
            var part = take(range, start, available);
            parts[paragraph] = part;
            var complete = part.End == range.End;
            positions[paragraph] = complete ? range.End + 1 : part.End;
            return (complete, Math.Min(available, Math.Max(1, part.End - start + (complete ? 1 : 0))));
        }

        (bool Complete, int Used) VisitCell(TableCell cell, int available)
        {
            var used = 0;
            foreach (var block in TextDocumentStoryTraversal.EnumerateCellBlocks(cell))
            {
                var result = block is Paragraph paragraph ? VisitParagraph(paragraph, available - used)
                    : block is Table table ? VisitTable(table, 0, table.Rows.Count, available - used) : (true, 0);
                used += result.Item2;
                if (!result.Item1) return (false, used);
            }
            return (true, used);
        }

        (bool Complete, int Used) VisitTable(Table table, int first, int count, int available)
        {
            var used = 0;
            var limit = first + count;
            for (var row = first; row < limit;)
            {
                var end = row + 1;
                while (end < limit && table.Rows[end].Cells.Any(c => c.VerticalMerge == VerticalMergeState.Continue)) end++;
                var groupUsed = 0;
                var complete = true;
                for (var r = row; r < end; r++)
                    foreach (var cell in table.Rows[r].Cells)
                    {
                        var result = VisitCell(cell, available - used);
                        groupUsed = Math.Max(groupUsed, result.Used);
                        complete &= result.Complete;
                    }
                used += groupUsed;
                if (!complete) return (false, used);
                row = end;
            }
            return (true, used);
        }

        var result = VisitTable(slice.Source, slice.FirstRow, slice.RowCount, budget);
        return new(parts, positions, result.Complete);
    }
}
