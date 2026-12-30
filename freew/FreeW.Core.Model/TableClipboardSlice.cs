namespace FreeW.Core.Model;

/// <summary>Creates an independent table containing the selected logical grid rectangle.</summary>
public static class TableClipboardSlice
{
    public static string PlainText(Table source, int firstRow, int lastRow, int firstColumn, int lastColumn)
    {
        var top = Math.Max(0, Math.Min(firstRow, lastRow));
        var bottom = Math.Min(source.Rows.Count - 1, Math.Max(firstRow, lastRow));
        var left = Math.Min(firstColumn, lastColumn);
        var right = Math.Max(firstColumn, lastColumn);
        return string.Join("\n", Enumerable.Range(top, Math.Max(0, bottom - top + 1)).Select(row =>
            string.Join("\t", TableGridProjection.ProjectRow(source.Rows[row])
                .Where(c => c.StartColumn <= right && c.EndColumnExclusive > left
                    && c.Cell.VerticalMerge != VerticalMergeState.Continue)
                .Select(c => c.Cell.PlainText))));
    }

    public static Table? Create(Table source, int firstRow, int lastRow, int firstColumn, int lastColumn,
        Action<Paragraph, Paragraph>? paragraphCloned = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var top = Math.Min(firstRow, lastRow);
        var bottom = Math.Max(firstRow, lastRow);
        var left = Math.Min(firstColumn, lastColumn);
        var right = Math.Max(firstColumn, lastColumn);
        if (top < 0 || bottom >= source.Rows.Count || left < 0 || right >= TableGridProjection.TableWidth(source))
            return null;

        var result = (Table)DocumentModelCloner.CloneBlock(source, RevisionClonePolicy.Preserve);
        if (paragraphCloned is not null)
            foreach (var (original, copy) in TableContentProjection.Paragraphs(source).Zip(TableContentProjection.Paragraphs(result)))
                paragraphCloned(original, copy);
        var rows = result.Rows.ToArray();
        for (var rowIndex = top; rowIndex <= bottom; rowIndex++)
        {
            var row = rows[rowIndex];
            var cells = new List<TableCell>();
            var start = int.MaxValue;
            var end = left;
            foreach (var projection in TableGridProjection.ProjectRow(row))
            {
                var lo = Math.Max(left, projection.StartColumn);
                var hi = Math.Min(right + 1, projection.EndColumnExclusive);
                if (lo >= hi) continue;
                var cell = projection.Cell;
                if (rowIndex == top && cell.VerticalMerge == VerticalMergeState.Continue)
                {
                    for (var previous = top - 1; previous >= 0; previous--)
                    {
                        if (TableGridProjection.At(rows[previous], projection.StartColumn) is not { } ancestor
                            || ancestor.Cell.VerticalMerge == VerticalMergeState.None)
                            break;
                        if (ancestor.Cell.VerticalMerge == VerticalMergeState.Restart)
                        {
                            cell = DocumentModelCloner.CloneTableCell(ancestor.Cell, RevisionClonePolicy.Preserve);
                            break;
                        }
                    }
                    cell.VerticalMerge = rowIndex < bottom ? VerticalMergeState.Restart : VerticalMergeState.None;
                }
                if (hi - lo != projection.Span)
                {
                    if (cell.WidthPt is { } width) cell.WidthPt = width * (hi - lo) / projection.Span;
                    cell.GridSpan = hi - lo;
                }
                start = Math.Min(start, lo);
                end = hi;
                cells.Add(cell);
            }
            row.Cells.Clear();
            row.Cells.AddRange(cells);
            row.GridBefore = cells.Count == 0 ? right - left + 1 : start - left;
            row.GridAfter = cells.Count == 0 ? 0 : right + 1 - end;
        }
        result.Rows.Clear();
        result.Rows.AddRange(rows.Skip(top).Take(bottom - top + 1));
        if (result.ColumnWidthsPt.Count > 0)
        {
            var widths = result.ColumnWidthsPt.Skip(left).Take(right - left + 1).ToArray();
            result.ColumnWidthsPt.Clear();
            result.ColumnWidthsPt.AddRange(widths);
            result.PreferredWidthPt = widths.Length == right - left + 1 ? widths.Sum() : null;
        }
        else result.PreferredWidthPt = null;
        result.PreferredWidthPercent = null;
        return result;
    }
}
