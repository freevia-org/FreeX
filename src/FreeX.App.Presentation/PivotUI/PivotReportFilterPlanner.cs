using FreeX.Core.Model;

namespace FreeX.App.Presentation.PivotUI;

/// <summary>
/// What Excel's report filter (page field) dropdown shows: either one pick from "(All)" plus the items, or,
/// with "Select Multiple Items" on, a checked subset of the items.
/// </summary>
public sealed record PivotReportFilterSelection(
    bool MultipleItems,
    string? SingleItem,
    IReadOnlyList<string> CheckedItems);

/// <summary>
/// Portable state and result building for Excel's report filter dropdown, shared by the WPF and Avalonia
/// hosts. Excel stores a single pick as the page field's current item and a multiple selection as hidden
/// items with multipleItemSelectionAllowed on; the model mirrors that with SelectedItem / SelectedItems /
/// <see cref="PivotFieldModel.MultipleItemSelectionAllowed"/>.
/// </summary>
public static class PivotReportFilterPlanner
{
    public const string AllItem = "(All)";

    public const string NoItemsCheckedMessage = "Select at least one item.";

    public static bool IsMultiple(PivotFieldModel field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.MultipleItemSelectionAllowed == true || field.SelectedItems is { Count: > 1 };
    }

    public static PivotReportFilterSelection Capture(PivotFieldModel field, IReadOnlyList<string> items)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(items);
        if (IsMultiple(field))
        {
            var selected = field.SelectedItems is { Count: > 0 } explicitItems
                ? new HashSet<string>(explicitItems, StringComparer.OrdinalIgnoreCase)
                : null;
            return new PivotReportFilterSelection(
                true,
                null,
                items.Where(item => selected is null || selected.Contains(item)).ToList());
        }

        var single = IsItem(field.SelectedItem)
            ? field.SelectedItem
            : field.SelectedItems is { Count: 1 } one && IsItem(one[0]) ? one[0] : null;
        single = single is null ? null : items.FirstOrDefault(item => string.Equals(item, single, StringComparison.OrdinalIgnoreCase)) ?? single;
        return new PivotReportFilterSelection(false, single, single is null ? items.ToList() : [single]);
    }

    /// <summary>
    /// Turning "Select Multiple Items" on checks the current pick (or every item for "(All)"); turning it off
    /// keeps a lone checked item as the pick and otherwise goes back to "(All)", as Excel does.
    /// </summary>
    public static PivotReportFilterSelection WithMultipleItems(
        PivotReportFilterSelection selection,
        bool multipleItems,
        IReadOnlyList<string> items)
    {
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(items);
        if (selection.MultipleItems == multipleItems)
            return selection;

        if (multipleItems)
            return new PivotReportFilterSelection(true, null, selection.SingleItem is { } single ? [single] : items.ToList());

        var lone = selection.CheckedItems.Count == 1 && items.Count > 1 ? selection.CheckedItems[0] : null;
        return new PivotReportFilterSelection(false, lone, lone is null ? items.ToList() : [lone]);
    }

    /// <summary>The single-pick list: "(All)" first, then the items, narrowed by the search text.</summary>
    public static IReadOnlyList<string> SingleChoices(IReadOnlyList<string> items, string? query)
    {
        ArgumentNullException.ThrowIfNull(items);
        var visible = VisibleItems(items, query);
        return string.IsNullOrWhiteSpace(query) ? [AllItem, .. visible] : visible;
    }

    public static IReadOnlyList<string> VisibleItems(IReadOnlyList<string> items, string? query)
    {
        ArgumentNullException.ThrowIfNull(items);
        return string.IsNullOrWhiteSpace(query)
            ? items
            : items.Where(item => item.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    /// <summary>
    /// The page field the selection describes. Every item checked is no filter. No item checked is refused
    /// (Excel disables OK then).
    /// </summary>
    public static bool TryApply(
        PivotFieldModel field,
        IReadOnlyList<string> items,
        PivotReportFilterSelection selection,
        out PivotFieldModel result,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(selection);
        error = null;
        if (!selection.MultipleItems)
        {
            var single = IsItem(selection.SingleItem) ? selection.SingleItem : null;
            result = field with
            {
                SelectedItem = single,
                SelectedItems = single is null ? null : [single],
                MultipleItemSelectionAllowed = field.MultipleItemSelectionAllowed is null ? null : false,
            };
            return true;
        }

        var checkedSet = new HashSet<string>(selection.CheckedItems, StringComparer.OrdinalIgnoreCase);
        var ordered = items.Where(checkedSet.Contains).ToList();
        if (ordered.Count == 0)
        {
            result = field;
            error = NoItemsCheckedMessage;
            return false;
        }

        var all = ordered.Count == items.Count;
        result = field with
        {
            SelectedItem = !all && ordered.Count == 1 ? ordered[0] : null,
            SelectedItems = all ? null : ordered,
            MultipleItemSelectionAllowed = true,
        };
        return true;
    }

    /// <summary>The page field list with <paramref name="updated"/> in place of its source field.</summary>
    public static IReadOnlyList<PivotFieldModel> ReplacePageField(PivotTableModel pivotTable, PivotFieldModel updated)
    {
        ArgumentNullException.ThrowIfNull(pivotTable);
        ArgumentNullException.ThrowIfNull(updated);
        return pivotTable.PageFields
            .Select(field => field.SourceFieldIndex == updated.SourceFieldIndex ? updated : field)
            .ToList();
    }

    private static bool IsItem(string? value) =>
        !string.IsNullOrWhiteSpace(value) && !string.Equals(value, AllItem, StringComparison.OrdinalIgnoreCase);
}
