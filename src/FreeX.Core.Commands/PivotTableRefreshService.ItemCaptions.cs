using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public static partial class PivotTableRefreshService
{
    /// <summary>
    /// The text a row or column item shows: the name it was renamed to by typing over it (its
    /// <see cref="PivotFieldItemState.Caption"/>), or the item's own label.
    /// </summary>
    internal static string ItemLabel(Workbook workbook, PivotTableModel pivotTable, PivotFieldModel field, string label)
    {
        if (field.ItemStates is not { } states)
            return label;

        foreach (var state in states)
        {
            if (!string.IsNullOrEmpty(state.Caption) &&
                TryResolveSharedItemDisplayLabel(workbook, pivotTable, field, state.ItemIndex, out var itemLabel) &&
                string.Equals(itemLabel, label, StringComparison.Ordinal))
            {
                return state.Caption;
            }
        }

        return label;
    }

    private static string ItemLabel(
        Workbook workbook,
        PivotTableModel pivotTable,
        IReadOnlyList<PivotFieldModel> fields,
        IReadOnlyList<string> key,
        int level) =>
        level < fields.Count ? ItemLabel(workbook, pivotTable, fields[level], key[level]) : key[level];

    /// <summary>
    /// The item label behind text read from a report cell: a renamed item's caption maps back to the
    /// item's own label, so code that finds items by the text in the cell keeps working.
    /// </summary>
    public static string ItemKeyForDisplayedText(Workbook workbook, PivotTableModel pivotTable, string text)
    {
        foreach (var field in pivotTable.RowFields.Concat(pivotTable.ColumnFields))
        {
            if (field.ItemStates is not { } states)
                continue;

            foreach (var state in states)
            {
                if (string.Equals(state.Caption, text, StringComparison.Ordinal) &&
                    TryResolveSharedItemDisplayLabel(workbook, pivotTable, field, state.ItemIndex, out var itemLabel))
                {
                    return itemLabel;
                }
            }
        }

        return text;
    }

    /// <summary>True when the pivot has any renamed item, so callers can skip the reverse lookup.</summary>
    public static bool HasItemCaptions(PivotTableModel pivotTable) =>
        pivotTable.RowFields.Concat(pivotTable.ColumnFields)
            .Any(field => field.ItemStates?.Any(state => !string.IsNullOrEmpty(state.Caption)) == true);
}
