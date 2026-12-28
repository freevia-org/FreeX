using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PivotUI;

/// <summary>
/// The pivot items under the grid selection, for Excel's "Group Selection" and "Ungroup" on items.
/// <see cref="IsGroupField"/> is true when the items are groups of a manual group field (e.g. "Group1" in
/// "Region2"), which Ungroup dissolves.
/// </summary>
public sealed record PivotGroupSelectionTarget(
    int SourceFieldIndex,
    IReadOnlyList<string> Items,
    bool IsGroupField);

/// <summary>
/// Maps the selected cells of a rendered PivotTable to the row or column field whose items they show, so
/// "Group Selection" can group exactly those items. Only text items are matched: Excel groups selected date
/// and number items through the Grouping dialog instead, which the caller opens when this returns null.
/// </summary>
public static class PivotGroupSelectionPlanner
{
    private const int MaxSelectedCells = 100_000;

    public static PivotGroupSelectionTarget? Resolve(
        Workbook workbook,
        Sheet sheet,
        PivotTableModel pivotTable,
        GridRange? selectedRange)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(pivotTable);
        if (selectedRange is not { } selection)
            return null;

        var texts = SelectedTexts(sheet, pivotTable.LastRenderedRange ?? pivotTable.TargetRange, selection);
        if (PivotTableRefreshService.HasItemCaptions(pivotTable))
            texts = texts.Select(text => PivotTableRefreshService.ItemKeyForDisplayedText(workbook, pivotTable, text)).ToList();
        if (texts.Count == 0)
            return null;

        var cache = CommandGuards.FindPivotCache(workbook, pivotTable);
        // Innermost row field first, then innermost column field: the field whose labels the user most
        // likely selected when captions repeat across levels.
        var candidates = pivotTable.RowFields.AsEnumerable().Reverse()
            .Concat(pivotTable.ColumnFields.AsEnumerable().Reverse())
            .Select(field => field.SourceFieldIndex)
            .Distinct();
        PivotGroupSelectionTarget? best = null;
        foreach (var fieldIndex in candidates)
        {
            var cacheField = cache is not null && fieldIndex >= 0 && fieldIndex < cache.Fields.Count
                ? cache.Fields[fieldIndex]
                : null;
            var isManualGroup = cacheField is { IsGroupingField: true, Grouping: PivotFieldGrouping.Discrete };
            if (cacheField is { IsGroupingField: true } && !isManualGroup)
                continue;
            if (cacheField is { Grouping: not PivotFieldGrouping.None } && !isManualGroup)
                continue;

            var captions = isManualGroup
                ? cacheField!.GroupItems ?? []
                : cacheField?.SharedItems ?? PivotSourceContext.ReadItems(workbook, sheet, pivotTable, fieldIndex);
            var known = new HashSet<string>(captions, StringComparer.OrdinalIgnoreCase);
            var matched = texts.Where(known.Contains).ToList();
            if (matched.Count > (best?.Items.Count ?? 0))
                best = new PivotGroupSelectionTarget(fieldIndex, matched, isManualGroup);
        }

        // Header and total captions ("Row Labels", "Grand Total") in the selection match no field and are ignored.
        return best;
    }

    private static List<string> SelectedTexts(Sheet sheet, GridRange pivotRange, GridRange selection)
    {
        var top = Math.Max(pivotRange.Start.Row, selection.Start.Row);
        var bottom = Math.Min(pivotRange.End.Row, selection.End.Row);
        var left = Math.Max(pivotRange.Start.Col, selection.Start.Col);
        var right = Math.Min(pivotRange.End.Col, selection.End.Col);
        var texts = new List<string>();
        if (top > bottom || left > right || (long)(bottom - top + 1) * (right - left + 1) > MaxSelectedCells)
            return texts;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var row = top; row <= bottom; row++)
        {
            for (var col = left; col <= right; col++)
            {
                if (sheet.GetValue(row, col) is TextValue { Value: var text } &&
                    !string.IsNullOrWhiteSpace(text) &&
                    seen.Add(text))
                {
                    texts.Add(text);
                }
            }
        }

        return texts;
    }
}
