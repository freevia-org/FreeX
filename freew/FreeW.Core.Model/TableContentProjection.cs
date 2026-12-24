namespace FreeW.Core.Model;

/// <summary>Projects table content in document order, including nested tables.</summary>
public static class TableContentProjection
{
    public static IEnumerable<Paragraph> Paragraphs(Table table) => Paragraphs(table, 0);

    private static IEnumerable<Paragraph> Paragraphs(Table table, int depth)
    {
        if (depth >= 32) yield break;
        foreach (var row in table.Rows)
        foreach (var projected in TableGridProjection.ProjectRow(row))
        {
            if (projected.Cell.VerticalMerge == VerticalMergeState.Continue) continue;
            var cell = projected.Cell;
            var nested = NestedTables(cell);
            for (var index = 0; index <= cell.Paragraphs.Count; index++)
            {
                foreach (var item in nested.Where(item => item.Offset == index))
                foreach (var paragraph in Paragraphs(item.Table, depth + 1))
                    yield return paragraph;
                if (index < cell.Paragraphs.Count) yield return cell.Paragraphs[index];
            }
        }
    }

    public static string PlainText(Table table) => PlainText(table, 0);

    private static string PlainText(Table table, int depth)
    {
        if (depth >= 32) return string.Empty;
        return string.Join("\n", table.Rows.Select(row => string.Join("\t",
            TableGridProjection.ProjectRow(row)
                .Where(cell => cell.Cell.VerticalMerge != VerticalMergeState.Continue)
                .Select(cell => CellText(cell.Cell, depth)))));
    }

    private static string CellText(TableCell cell, int depth)
    {
        var parts = new List<string>();
        var nested = NestedTables(cell);
        for (var index = 0; index <= cell.Paragraphs.Count; index++)
        {
            foreach (var item in nested.Where(item => item.Offset == index))
                parts.Add(PlainText(item.Table, depth + 1));
            if (index < cell.Paragraphs.Count) parts.Add(cell.Paragraphs[index].PlainText);
        }
        return string.Join("\n", parts);
    }

    private static (int Offset, Table Table)[] NestedTables(TableCell cell) =>
        cell.NestedTables.Select((table, index) => (
            Offset: index < cell.NestedTableParagraphOffsets.Count
                ? Math.Clamp(cell.NestedTableParagraphOffsets[index], 0, cell.Paragraphs.Count) : 0,
            Table: table))
            .OrderBy(item => item.Offset).ToArray();
}
