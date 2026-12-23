using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

internal readonly record struct TableMergeRectangle(int FirstRow, int LastRow, int FirstColumn, int LastColumn);

internal static class TableMergeRectanglePlanner
{
    // Include whole existing merged cells, including their vertical continuation rows.
    public static TableMergeRectangle? Plan(Table table, int firstRow, int lastRow, int firstColumn, int lastColumn)
    {
        if (firstRow < 0 || lastRow >= table.Rows.Count || firstRow > lastRow
            || firstColumn < 0 || firstColumn > lastColumn)
            return null;

        var checkedChains = new HashSet<(int Row, int Column)>();
        var changed = true;
        while (changed)
        {
            changed = false;
            if ((long)lastColumn - firstColumn + 1 > TableGridProjection.MaximumGridSpan)
                return null;
            var scanFirst = firstRow;
            var scanLast = lastRow;
            for (var rowIndex = scanFirst; rowIndex <= scanLast; rowIndex++)
            {
                var row = table.Rows[rowIndex];
                if (TableGridProjection.At(row, firstColumn) is null
                    || TableGridProjection.At(row, lastColumn) is null)
                    return null;

                foreach (var cell in TableGridProjection.ProjectRow(row))
                {
                    if (cell.EndColumnExclusive <= firstColumn || cell.StartColumn > lastColumn)
                        continue;
                    if (cell.Cell.GridSpan < 1 || cell.Cell.GridSpan > TableGridProjection.MaximumGridSpan)
                        return null;
                    if (cell.StartColumn < firstColumn) { firstColumn = cell.StartColumn; changed = true; }
                    if (cell.EndColumnExclusive - 1 > lastColumn)
                    {
                        lastColumn = cell.EndColumnExclusive - 1;
                        changed = true;
                    }

                    if (cell.Cell.VerticalMerge == VerticalMergeState.None
                        || checkedChains.Contains((rowIndex, cell.StartColumn)))
                        continue;
                    var head = rowIndex;
                    var current = cell;
                    while (current.Cell.VerticalMerge == VerticalMergeState.Continue)
                    {
                        if (--head < 0 || TableGridProjection.StartingAt(table.Rows[head], cell.StartColumn) is not { } previous
                            || previous.Span != cell.Span || previous.Cell.VerticalMerge == VerticalMergeState.None)
                            return null;
                        current = previous;
                    }
                    if (current.Cell.VerticalMerge != VerticalMergeState.Restart)
                        return null;
                    var tail = rowIndex;
                    while (tail + 1 < table.Rows.Count
                        && TableGridProjection.At(table.Rows[tail + 1], cell.StartColumn) is { } next
                        && next.Cell.VerticalMerge == VerticalMergeState.Continue)
                    {
                        if (next.StartColumn != cell.StartColumn || next.Span != cell.Span)
                            return null;
                        tail++;
                    }
                    for (var member = head; member <= tail; member++)
                        checkedChains.Add((member, cell.StartColumn));
                    if (head < firstRow) { firstRow = head; changed = true; }
                    if (tail > lastRow) { lastRow = tail; changed = true; }
                }
            }
        }
        return new TableMergeRectangle(firstRow, lastRow, firstColumn, lastColumn);
    }
}
