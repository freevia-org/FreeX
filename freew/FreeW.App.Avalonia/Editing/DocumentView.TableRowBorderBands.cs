using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    /// <summary>
    /// Horizontal border bands separate the content of ordinary automatic rows. Rectangles meet
    /// at each band's centre; half its thickness belongs to each adjacent row. At the perimeter
    /// the remaining half is outside the first/last row. Word's custom-border reference has a
    /// 3pt opening band and 6pt shared double rules, with zero authored vertical cell margins.
    /// Word retains the largest authored band even when paint conflict resolution hides that
    /// edge: the reference's second-row double bottom loses to a following wave, but its 6pt
    /// extent still separates the content. Paint ownership therefore cannot measure these bands.
    /// </summary>
    private double[] BodyTableRowBorderBands(Table table, double[] columnOffsets)
    {
        var bands = new double[table.Rows.Count + 1];
        // Authored heights, vertical merges, independent spaced cells and recursive/floating
        // tables have their own geometry contracts. Their border/content interaction still needs
        // separate Word controls; do not silently change those contracts with this flow fix.
        if (table.FloatingPosition is not null || table.CellSpacingPt is > 0
            || table.Rows.Any(row => row.HeightPt is not null || row.IsRepeatingHeader
                || row.GridBefore != 0 || row.GridAfter != 0
                || row.Cells.Any(cell => cell.VerticalMerge != VerticalMergeState.None || cell.NestedTables.Count != 0)))
            return bands;

        for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            foreach (var projected in TableGridProjection.ProjectRow(table.Rows[rowIndex]))
            {
                if (projected.StartColumn >= columnOffsets.Length - 1) break;
                var borders = projected.Cell.Borders;
                var plan = TableCellBorderVisualPlanner.Build(borders, PxPerPoint);
                if (borders?.NoTop != true)
                    bands[rowIndex] = Math.Max(bands[rowIndex],
                        TableCellBorderVisualPlanner.StrokeExtentDip(plan.Edge(TableCellBorderVisualEdge.Top)));
                if (borders?.NoBottom != true)
                    bands[rowIndex + 1] = Math.Max(bands[rowIndex + 1],
                        TableCellBorderVisualPlanner.StrokeExtentDip(plan.Edge(TableCellBorderVisualEdge.Bottom)));
            }
        }
        return bands;
    }
}
